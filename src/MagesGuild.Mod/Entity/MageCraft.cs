using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MagesGuild.Core;
using Func = System.Func<Vintagestory.API.Common.ItemStack, bool>;
using runelore;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace MagesGuild.Mod;

/// <summary>
/// How a mage makes runes, the way a player would: pick up loose stones, knap blank runes on a knapping surface,
/// break branches for sticks and a log for the altar, make a flint knife and harvest reeds with it, grid-craft a
/// primitive wand and a rune altar (placed, hidden, near home), then lay blanks on the altar, drop the reagent
/// beside it and work it with the wand. Every block broken and every item made is real; it all takes time.
/// </summary>
public sealed class MageCraft
{
    readonly EntityMage me;
    IWorldAccessor World => me.World;
    MagesGuildConfig Cfg => MagesGuildSystem.Instance.Config;

    public MageCraft(EntityMage me) { this.me = me; }

    /// <summary>What the mage is doing right now; null when there's nothing to do.</summary>
    public string Doing { get; private set; }
    public string LastProblem { get; private set; }

    // What runes we make, from what (first match wins): rune code, reagent item code, tool needed to harvest it
    static readonly (string rune, string reagent)[] Makeable =
    {
        ("runelore:rune-water", "game:cattailtops"),
        ("runelore:rune-air", "game:papyrustops"),
        ("runelore:rune-alpha", "game:stick"),
        ("runelore:rune-earth", "game:stone-*"),
        // Teleport and Portal runes: loose quartz crystals and native gold or silver picked off the surface
        ("runelore:rune-balance", "game:clearquartz"),
        ("runelore:rune-epsilon", "game:nugget-nativegold"),
        ("runelore:rune-epsilon", "game:nugget-nativesilver"),
    };

    const string Blank = "runelore:rune-blank";
    static bool Is(ItemStack s, string wildcard) => WildcardUtil.Match(new AssetLocation(wildcard), s.Collectible.Code);

    // ------------------------------------------------------------------ the plan

    BlockPos targetBlock;
    string targetFor;
    BlockPos workPos;
    KnappingRecipe knapping;
    float timer;
    BlockPos altarPos;
    long altarStepMs;
    int altarStage;
    string altarRune, altarReagent;

    /// <summary>Decide the next step. Returns a place to walk to (or null if the mage can work here, or has nothing to do).</summary>
    public Vec3d Plan(Vec3d home)
    {
        LastProblem = null;
        if (workPos != null || altarStage > 0) return null; // mid-task

        // A wand to work the altar
        if (me.Count("runelore:runewand-*") == 0)
            return Need("runelore:runewand-primitive", home);

        // An altar near home
        altarPos ??= FindAltar(home);
        if (altarPos == null || World.BlockAccessor.GetBlock(altarPos).Code?.Path != "runealtar")
        {
            altarPos = null;
            return Need("runelore:runealtar", home);
        }

        // The runes we are short of, fewest first; for each, a reagent we carry or can find
        string firstProblem = null;
        foreach (var rune in Makeable.Select(r => r.rune).Distinct().Where(r => me.Count(r) < Cfg.RuneTarget).OrderBy(r => me.Count(r)))
        {
            var ways = Makeable.Where(r => r.rune == rune).OrderByDescending(r => me.Count(r.reagent) > 0).ToList();
            foreach (var way in ways)
            {
                var recipe = AltarRecipeFor(way.rune, way.reagent);
                if (recipe == null) continue;
                int blanks = recipe.Value.catalyst;
                if (me.Count(way.reagent) < 1)
                {
                    LastProblem = null;
                    var go = Need(way.reagent, home);
                    if (go != null) return go;
                    if (LastProblem == null && me.Count(way.reagent) < 1) return null; // busy making it here
                    firstProblem ??= LastProblem;
                    if (me.Count(way.reagent) < 1) continue; // none to be had nearby: try another way, or another rune
                }
                if (me.Count(Blank) < blanks) { LastProblem = null; return Need(Blank, home, blanks); }
                // To the altar
                Doing = "making " + way.rune;
                if (me.Pos.XYZ.SquareDistanceTo(altarPos.ToVec3d().Add(0.5, 0, 0.5)) > 9) return altarPos.ToVec3d().Add(0.5, 0, 1.5);
                altarRune = way.rune;
                altarReagent = way.reagent;
                altarStage = 1;
                return null;
            }
        }
        Doing = null;
        LastProblem = firstProblem;
        return null;
    }

    /// <summary>Work on whatever is in hand; call every tick. True while busy here.</summary>
    public bool Work(float dt)
    {
        if (workPos != null) return Knap(dt);
        if (altarStage > 0) return WorkAltar();
        if (targetBlock != null && me.Pos.XYZ.SquareDistanceTo(targetBlock.ToVec3d().Add(0.5, 0.5, 0.5)) < 20) return Harvest(dt);
        return false;
    }

    /// <summary>Get n of an item: from the pouch, by making it, or from the land. Returns where to walk, if anywhere.</summary>
    Vec3d Need(string code, Vec3d home, int n = 1, int depth = 0)
    {
        if (depth > 4) { LastProblem = "can't see how to get " + code; return null; }
        if (me.Count(code) >= n) return null;
        Doing = "getting " + code;

        if (code == Blank)
        {
            var r = KnapRecipeFor(Blank);
            if (r == null) { LastProblem = "no knapping recipe for blank runes"; return null; }
            // Two stones: one laid down and knapped, one in the hand to strike with
            if (me.Count(s => r.Ingredient.SatisfiesAsIngredient(s, false)) < 2) return GatherFor("game:stone-*", home, s => r.Ingredient.SatisfiesAsIngredient(s, false));
            StartKnap(r);
            return null;
        }
        if (code == "runelore:runealtar")
        {
            var g = GridFor("runelore:runealtar");
            if (g == null) { LastProblem = "no altar recipe"; return null; }
            if (MissingN(g) is (string mc, int mn)) return Need(mc, home, mn, depth + 1);
            var spot = AltarSpot(home);
            if (spot == null) { LastProblem = "no hidden spot for an altar"; return null; }
            if (me.Pos.XYZ.SquareDistanceTo(spot.ToVec3d().Add(0.5, 0, 0.5)) > 16) return spot.ToVec3d().Add(0.5, 0, 1.5);
            var made = Craft(g);
            if (made?.Block == null) return null;
            World.BlockAccessor.SetBlock(made.Block.BlockId, spot);
            World.PlaySoundAt(new AssetLocation("sounds/block/planks"), spot.X + 0.5, spot.Y, spot.Z + 0.5, null, true, 16);
            altarPos = spot;
            MagesGuildSystem.Instance.Crafted(me, "a rune altar");
            return null;
        }
        // Grid-made things (wand, knife)
        if (code.StartsWith("runelore:runewand") || code.StartsWith("game:knife-") || code.StartsWith("game:axe-"))
        {
            var g = GridFor(code);
            if (g == null) { LastProblem = "no recipe for " + code; return null; }
            if (MissingN(g) is (string mc, int mn)) return Need(mc, home, mn, depth + 1);
            var made = Craft(g);
            if (made != null) { me.Put(made); MagesGuildSystem.Instance.Crafted(me, made.GetName()); }
            return null;
        }
        if (code.StartsWith("game:knifeblade") || code.StartsWith("game:axehead"))
        {
            // Of the ways to knap it, one whose stone we carry, else one whose stone is nearest to hand
            var all = KnapRecipesFor(code).ToList();
            if (all.Count == 0) { LastProblem = "no knapping recipe for " + code; return null; }
            var r = all.OrderByDescending(k => me.Count(st => k.Ingredient.SatisfiesAsIngredient(st, false))).First();
            if (me.Count(st => r.Ingredient.SatisfiesAsIngredient(st, false)) < 2)
                return GatherFor("game:flint", home, st => all.Any(k => k.Ingredient.SatisfiesAsIngredient(st, false)) && Is(st, "game:flint"))
                    ?? GatherFor("game:stone-*", home, st => all.Any(k => k.Ingredient.SatisfiesAsIngredient(st, false)));
            StartKnap(r);
            return null;
        }
        // From the land; reeds want a knife
        bool needsKnife = code is "game:cattailtops" or "game:papyrustops";
        if (needsKnife && me.Count("game:knife-*") == 0) return Need("game:knife-*", home, 1, depth + 1);
        // Trees are felled with an axe (a log can't be broken by hand)
        if (code.StartsWith("game:log") && me.Count("game:axe-*") == 0) return Need("game:axe-*", home, 1, depth + 1);
        return GatherFor(code, home, s => Is(s, code));
    }

    // ------------------------------------------------------------------ gathering

    readonly Dictionary<string, long> searchedAt = new();
    /// <summary>Places the mage tried and failed to reach, and when; skipped for five minutes.</summary>
    readonly Dictionary<BlockPos, long> unreachable = new();
    long targetSince;
    bool Unreachable(BlockPos p) => unreachable.TryGetValue(p, out var t) && World.ElapsedMilliseconds - t < 300000;

    Vec3d GatherFor(string what, Vec3d home, Func wanted)
    {
        if (targetBlock != null && targetFor == what && World.BlockAccessor.GetBlock(targetBlock).Id != 0)
        {
            // Can't get there (no path, walled in): give it up for a while and look for another
            if (World.ElapsedMilliseconds - targetSince < 45000) return Beside(targetBlock);
            unreachable[targetBlock.Copy()] = World.ElapsedMilliseconds;
            targetBlock = null;
        }
        if (searchedAt.TryGetValue(what, out var t) && World.ElapsedMilliseconds - t < 30000) { LastProblem = "nothing nearby gives " + what; return null; }
        searchedAt[what] = World.ElapsedMilliseconds;
        targetBlock = FindSource(home, wanted);
        targetFor = what;
        targetSince = World.ElapsedMilliseconds;
        if (targetBlock == null) { LastProblem = "nothing nearby gives " + what; return null; }
        searchedAt.Remove(what);
        return Beside(targetBlock);
    }

    /// <summary>A place to stand within arm's reach of a block (the block itself is solid, so nobody can path into it).</summary>
    Vec3d Beside(BlockPos b)
    {
        var ba = World.BlockAccessor;
        Vec3d best = null; double bestD = double.MaxValue;
        foreach (var f in BlockFacing.HORIZONTALS)
            for (int dy = -1; dy <= 1; dy++)
            {
                var p = b.AddCopy(f).Add(0, dy, 0);
                if (ba.GetBlock(p).CollisionBoxes?.Length > 0 || ba.GetBlock(p.UpCopy()).CollisionBoxes?.Length > 0) continue;
                if (!(ba.GetBlock(p.DownCopy()).CollisionBoxes?.Length > 0)) continue;
                var v = p.ToVec3d().Add(0.5, 0, 0.5);
                double d = v.SquareDistanceTo(me.Pos.XYZ);
                if (d < bestD) { bestD = d; best = v; }
            }
        return best ?? b.ToVec3d().Add(0.5, 0, 0.5);
    }

    /// <summary>Tools the mage carries, for drops that need one (reeds need a knife).</summary>
    HashSet<EnumTool> Tools() => me.Pouch.Where(s => s.Itemstack?.Collectible?.Tool != null).Select(s => s.Itemstack.Collectible.Tool.Value).ToHashSet();

    /// <summary>The best mining tier among the tools carried (0 = bare hands), as a player's held tool would give.</summary>
    /// <summary>Can a carried tool (or bare hands) break this block at all, as the game rules for a player?</summary>
    bool CanBreak(Block b) => b.RequiredMiningTier == 0 || me.Pouch.Any(s => s.Itemstack?.Collectible is CollectibleObject c
        && c.ToolTier >= b.RequiredMiningTier && c.MiningSpeed != null && c.MiningSpeed.ContainsKey(b.BlockMaterial));

    bool Drops(Block b, Func wanted, HashSet<EnumTool> tools) =>
        b.Drops != null && CanBreak(b) && b.Drops.Any(d => d?.ResolvedItemstack != null && (d.Tool == null || tools.Contains(d.Tool.Value)) && wanted(d.ResolvedItemstack));

    BlockPos FindSource(Vec3d home, Func wanted)
    {
        var ba = World.BlockAccessor;
        var tools = Tools();
        int r = Cfg.GatherRadius;
        var c = home.AsBlockPos;
        var pos = new BlockPos(0, 0, 0, 0);
        BlockPos best = null; double bestD = double.MaxValue;
        var cache = new Dictionary<int, bool>();
        for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            {
                pos.Set(c.X + dx, 0, c.Z + dz);
                if (ba.GetChunkAtBlockPos(pos) == null) continue;
                int top = ba.GetTerrainMapheightAt(pos);
                for (int y = top - 1; y <= top + 14; y++)
                {
                    pos.Y = y;
                    var b = ba.GetBlock(pos);
                    if (b.Id == 0) continue;
                    if (!cache.TryGetValue(b.Id, out bool ok)) cache[b.Id] = ok = Drops(b, wanted, tools);
                    if (!ok || Unreachable(pos)) continue;
                    double d = dx * dx + dz * dz + (y - c.Y) * (y - c.Y) * 4;
                    if (d < bestD) { bestD = d; best = pos.Copy(); }
                }
            }
        return best;
    }

    bool Harvest(float dt)
    {
        var ba = World.BlockAccessor;
        var b = ba.GetBlock(targetBlock);
        if (b.Id == 0) { targetBlock = null; return false; }
        timer += dt;
        // Breaking takes as long as the block's toughness and the best carried tool say, as for a player
        var tool = me.Pouch.Where(sl => sl.Itemstack?.Collectible?.MiningSpeed?.ContainsKey(b.BlockMaterial) == true && sl.Itemstack.Collectible.ToolTier >= b.RequiredMiningTier)
            .OrderByDescending(sl => sl.Itemstack.Collectible.MiningSpeed[b.BlockMaterial]).FirstOrDefault();
        if (tool == null && !CanBreak(b)) { targetBlock = null; return false; }
        float speed = tool?.Itemstack.Collectible.MiningSpeed[b.BlockMaterial] ?? 1f;
        if (timer < Math.Max(0.5f, b.Resistance / Math.Max(0.1f, speed))) { if (timer < dt * 2) me.AnimManager.StartAnimation("hit"); return true; }
        timer = 0;
        if (tool != null) { tool.Itemstack.Collectible.DamageItem(World, me, tool, 1); tool.MarkDirty(); }
        var tools = Tools();
        var got = new List<ItemStack>();
        foreach (var d in b.Drops ?? Array.Empty<BlockDropItemStack>())
        {
            if (d == null || (d.Tool != null && !tools.Contains(d.Tool.Value))) continue;
            var st = d.GetNextItemStack(1);
            if (st != null) got.Add(st);
            if (d.LastDrop) break;
        }
        ba.SetBlock(0, targetBlock);
        ba.TriggerNeighbourBlockUpdate(targetBlock);
        World.PlaySoundAt(new AssetLocation("sounds/block/dirt"), targetBlock.X + 0.5, targetBlock.Y, targetBlock.Z + 0.5, null, true, 16);
        foreach (var st in got)
        {
            var left = me.Put(st);
            if (left != null) World.SpawnItemEntity(left, targetBlock.ToVec3d().Add(0.5, 0.5, 0.5));
        }
        targetBlock = null;
        MagesGuildSystem.Instance.SyncPouch(me);
        return false;
    }

    // ------------------------------------------------------------------ knapping (as holyorder's knights do it)

    static readonly FieldInfo KnapRecipeField = typeof(BlockEntityKnappingSurface).GetField("selectedRecipeId", BindingFlags.Instance | BindingFlags.NonPublic);

    IEnumerable<KnappingRecipe> KnapRecipesFor(string outCode) =>
        World.Api.GetKnappingRecipes().Where(r => r.Enabled && r.Output?.ResolvedItemStack != null && Is(r.Output.ResolvedItemStack, outCode));

    KnappingRecipe KnapRecipeFor(string outCode) =>
        World.Api.GetKnappingRecipes().FirstOrDefault(r => r.Enabled && r.Output?.ResolvedItemStack != null && Is(r.Output.ResolvedItemStack, outCode));

    BlockPos WorkSpotBeside()
    {
        var ba = World.BlockAccessor;
        var here = me.Pos.AsBlockPos;
        foreach (var f in BlockFacing.HORIZONTALS)
        {
            var p = here.AddCopy(f);
            if (ba.GetBlock(p).Replaceable < 6000 || ba.GetBlock(p).IsLiquid()) continue;
            if (ba.GetBlock(p.DownCopy()).SideSolid[BlockFacing.UP.Index]) return p;
        }
        return null;
    }

    void StartKnap(KnappingRecipe r)
    {
        var ba = World.BlockAccessor;
        var slot = me.FirstSlot(s => r.Ingredient.SatisfiesAsIngredient(s, false));
        var spot = WorkSpotBeside();
        var surface = World.GetBlock(new AssetLocation("knappingsurface"));
        if (slot == null || spot == null || surface == null) { LastProblem = "no room to knap"; return; }
        var laid = slot.TakeOut(1); slot.MarkDirty();
        ba.SetBlock(surface.BlockId, spot);
        if (ba.GetBlockEntity(spot) is not BlockEntityKnappingSurface be) { me.Put(laid); return; }
        be.BaseMaterial = laid;
        be.CreateInitialWorkItem();
        KnapRecipeField?.SetValue(be, r.RecipeId);
        be.MarkDirty(true);
        workPos = spot;
        knapping = r;
        timer = 0;
        Doing = "knapping " + r.Output.ResolvedItemStack.GetName();
    }

    bool Knap(float dt)
    {
        var ba = World.BlockAccessor;
        if (ba.GetBlockEntity(workPos) is not BlockEntityKnappingSurface ks) { workPos = null; return false; }
        timer += dt;
        if (timer < Cfg.StrokeSeconds) return true;
        timer = 0;
        me.AnimManager.StartAnimation("hit");
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                if (ks.Voxels[x, z] && !knapping.Voxels[x, 0, z])
                {
                    ks.Voxels[x, z] = false;
                    ks.MarkDirty(true);
                    World.PlaySoundAt(new AssetLocation("sounds/player/knap" + (World.Rand.Next(2) + 1)), me, null, true, 12);
                    return true;
                }
        // Shaped: the piece comes off the surface
        me.Put(knapping.Output.ResolvedItemStack.Clone());
        ba.SetBlock(0, workPos);
        workPos = null;
        MagesGuildSystem.Instance.SyncPouch(me);
        return false;
    }

    // ------------------------------------------------------------------ grid crafting (as a player does in the inventory)

    GridRecipe GridFor(string outCode) =>
        World.GridRecipes.Where(r => r.Enabled && r.Output?.ResolvedItemStack != null && r.ResolvedIngredients != null && Is(r.Output.ResolvedItemStack, outCode))
            .OrderBy(GridScore).FirstOrDefault();

    /// <summary>How hard a recipe is to make from here: 0 now, 1 its missing parts knap from stone we carry,
    /// 2 they knap from some stone, 3 otherwise (metal, say).</summary>
    int GridScore(GridRecipe r)
    {
        var missing = r.ResolvedIngredients.Where(i => i != null && !i.IsTool && me.Count(st => i.SatisfiesAsIngredient(st, false)) < Math.Max(1, i.Quantity)).ToList();
        if (missing.Count == 0) return 0;
        int worst = 1;
        foreach (var i in missing)
        {
            var code = i.Code.ToString();
            var knaps = KnapRecipesFor(code).ToList();
            if (knaps.Count == 0)
            {
                // A part others knap but this one isn't (a copper axe head, say): smithed, out of reach
                int dash = code.LastIndexOf('-');
                if (dash > 0 && KnapRecipesFor(code.Substring(0, dash) + "-*").Any()) return 3;
                continue; // gathered from the land (a stick)
            }
            if (!knaps.Any(kr => me.Count(st => kr.Ingredient.SatisfiesAsIngredient(st, false)) > 0)) worst = 2;
        }
        return worst;
    }

    string Missing(GridRecipe r) => MissingN(r)?.code;

    /// <summary>The first ingredient the pouch can't supply (its code and how many are needed), or null if the recipe can be made now.</summary>
    (string code, int need)? MissingN(GridRecipe r)
    {
        foreach (var g in r.ResolvedIngredients.Where(i => i != null).GroupBy(i => i.Code.ToString()))
        {
            var ing = g.First();
            int need = g.Sum(i => i.IsTool ? 1 : Math.Max(1, i.Quantity));
            int have = me.Count(s => ing.SatisfiesAsIngredient(s, false));
            if (have < need) return (ing.Code.ToString(), need);
        }
        return null;
    }

    ItemStack Craft(GridRecipe r)
    {
        if (Missing(r) != null) return null;
        foreach (var ing in r.ResolvedIngredients.Where(i => i != null))
        {
            var slot = me.FirstSlot(s => ing.SatisfiesAsIngredient(s, false));
            if (slot == null) return null;
            if (ing.IsTool) { slot.Itemstack.Collectible.DamageItem(World, me, slot, ing.ToolDurabilityCost); continue; }
            me.Remove(s => ing.SatisfiesAsIngredient(s, false), Math.Max(1, ing.Quantity));
        }
        MagesGuildSystem.Instance.SyncPouch(me);
        return r.Output.ResolvedItemStack.Clone();
    }

    // ------------------------------------------------------------------ the altar

    BlockPos FindAltar(Vec3d home)
    {
        var ba = World.BlockAccessor;
        int r = 24;
        var c = home.AsBlockPos;
        BlockPos found = null;
        ba.WalkBlocks(c.AddCopy(-r, -8, -r), c.AddCopy(r, 12, r), (b, x, y, z) => { if (found == null && b.Code?.Path == "runealtar" && b.Code.Domain == "runelore") found = new BlockPos(x, y, z, 0); });
        return found;
    }

    /// <summary>Out of the way: a free spot on solid ground a little away from home, toward the cell's meeting place.</summary>
    BlockPos chosenSpot;
    long chosenAt;

    /// <summary>A free, firm spot 8-18 blocks from home. Once chosen it is kept while it stays free.</summary>
    BlockPos AltarSpot(Vec3d home)
    {
        var ba = World.BlockAccessor;
        bool Free(BlockPos p) => ba.GetBlock(p).Replaceable >= 6000 && !ba.GetBlock(p).IsLiquid() && ba.GetBlock(p.DownCopy()).SideSolid[BlockFacing.UP.Index];
        if (chosenSpot != null && Free(chosenSpot) && World.ElapsedMilliseconds - chosenAt < 45000) return chosenSpot;
        if (chosenSpot != null) unreachable[chosenSpot] = World.ElapsedMilliseconds;
        chosenSpot = null;
        chosenAt = World.ElapsedMilliseconds;
        for (int tries = 0; tries < 24; tries++)
        {
            double a = World.Rand.NextDouble() * Math.PI * 2, d = 8 + World.Rand.NextDouble() * 10;
            var p = new BlockPos((int)(home.X + Math.Cos(a) * d), 0, (int)(home.Z + Math.Sin(a) * d), 0);
            if (ba.GetChunkAtBlockPos(p) == null) continue;
            p.Y = ba.GetTerrainMapheightAt(p) + 1;
            if (Free(p) && !Unreachable(p)) return chosenSpot = p;
        }
        return null;
    }

    (int catalyst, int yield)? AltarRecipeFor(string rune, string reagent)
    {
        var ms = World.Api.ModLoader.GetModSystem<RuneloreMS>();
        foreach (var r in ms.AltarRecipes)
        {
            if (!r.OutputItems.Keys.Any(k => k == rune)) continue;
            if (!r.Reagents.Keys.Any(k => WildcardUtil.Match(new AssetLocation(k), new AssetLocation(reagent.Replace("*", "granite"))) || k == reagent)) continue;
            return (r.CatalystAmt, r.OutputItems[rune]);
        }
        return null;
    }

    bool WorkAltar()
    {
        var ba = World.BlockAccessor;
        if (ba.GetBlockEntity(altarPos) is not RuneAltarBe altar) { altarStage = 0; altarPos = null; return false; }
        var reagent = altarReagent;
        long now = World.ElapsedMilliseconds;
        switch (altarStage)
        {
            case 1:
            {
                var rec = AltarRecipeFor(altarRune, reagent);
                var blanks = me.FirstSlot(s => Is(s, Blank));
                var item = me.FirstSlot(s => Is(s, reagent));
                if (rec == null || blanks == null || item == null || me.Count(Blank) < rec.Value.catalyst) { altarStage = 0; return false; }
                // Blanks on the altar, the reagent on the ground beside it
                int laid = 0;
                while (laid < rec.Value.catalyst && me.FirstSlot(s => Is(s, Blank)) is ItemSlot bs) laid += altar.AddCatalyst(bs, rec.Value.catalyst - laid);
                var one = item.TakeOut(1); item.MarkDirty();
                World.SpawnItemEntity(one, altarPos.ToVec3d().Add(0.5, 1.1, 0.5), new Vec3d());
                me.AnimManager.StartAnimation("hit");
                altarStage = 2; altarStepMs = now + 1500;
                return true;
            }
            case 2:
                if (now < altarStepMs) return true;
                me.AnimManager.StartAnimation("hit");
                altar.CraftFor(me);
                World.PlaySoundAt(new AssetLocation("runelore:sounds/spellcast"), altarPos.X + 0.5, altarPos.Y + 1, altarPos.Z + 0.5, null, true, 16);
                altarStage = 3; altarStepMs = now + 1500;
                return true;
            default:
                if (now < altarStepMs) return true;
                // Pick up what the altar made (and anything left over), take back unused blanks
                foreach (var e in World.GetEntitiesAround(altarPos.ToVec3d().Add(0.5, 1, 0.5), 3, 3, e => e is EntityItem ei && ei.Alive && ei.Itemstack != null).OfType<EntityItem>())
                {
                    var left = me.Put(e.Itemstack);
                    if (left == null) e.Die(EnumDespawnReason.PickedUp);
                    else { e.Itemstack = left; e.Slot.Itemstack = left; }
                }
                if (altar.TakeContents() is ItemStack back) { var left = me.Put(back); if (left != null) World.SpawnItemEntity(left, altarPos.ToVec3d().Add(0.5, 1, 0.5)); }
                altarStage = 0;
                MagesGuildSystem.Instance.SyncPouch(me);
                MagesGuildSystem.Instance.Crafted(me, altarRune);
                return false;
        }
    }
}
