using Atlas.XUnit;
using MagesGuild.Core;
using MagesGuild.Mod;
using runelore;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace MagesGuild.Scenarios;

/// <summary>The Guild on a real server: founding, bodies, casting with real runes, pass-phrases, death.</summary>
[AtlasWorld]
public class GuildScenarios : AtlasScenarioBase
{
    IWorldAccessor W => World.Api.World;
    Vintagestory.API.Server.IServerWorldAccessor SW => (Vintagestory.API.Server.IServerWorldAccessor)World.Api.World;
    static MagesGuildSystem Sys => MagesGuildSystem.Instance!;
    static Atlas.Api.ITestPlayer? watcher;

    async Task<Atlas.Api.ITestPlayer> Watcher()
    {
        watcher ??= await World.JoinPlayer("witchfinder");
        return watcher;
    }

    async Task Founded()
    {
        await Watcher();
        if (!Sys.Brain!.S.Founded) Sys.Found(null);
        Assert.True(Sys.Brain.S.Founded);
    }

    async Task<EntityMage> SomeBody()
    {
        await Founded();
        bool InCell(EntityMage e) => e.Alive && Sys.RecordOf(e) is Mage m && m.CellId != null && m.Status == MageStatus.Hidden;
        await World.Until(() => SW.LoadedEntities.Values.OfType<EntityMage>().Any(InCell), 900);
        return SW.LoadedEntities.Values.OfType<EntityMage>().First(InCell);
    }

    [AtlasScenario]
    public void Content_loads()
    {
        Assert.NotNull(W.GetEntityType(new AssetLocation("magesguild:mage-male")));
        Assert.NotNull(W.GetEntityType(new AssetLocation("magesguild:mage-female")));
        Assert.NotNull(RuneloreApi.GetSpell(World.Api, "healother"));
        foreach (var code in new[] { "attune", "teleport", "portal", "closeportal" }) Assert.NotNull(RuneloreApi.GetSpell(World.Api, code));
        Assert.NotNull(W.GetEntityType(new AssetLocation("runelore:portal")));
        Assert.NotNull(W.GetItem(new AssetLocation("runelore:rune-balance")));
        Assert.NotNull(MagesGuildSystem.Instance);
    }

    [AtlasScenario]
    public async Task Twenty_mages_are_founded_with_a_cell_at_spawn_and_their_pouches()
    {
        await Founded();
        var s = Sys.Brain!.S;
        Assert.Equal(20, s.Mages.Count);
        Assert.Equal(7, s.Council.Count);
        Assert.NotEmpty(s.Cells);
        // (another scenario may already have killed one; the dead drop their pouch)
        Assert.All(s.Mages.Where(m => m.Status != MageStatus.Dead), m => Assert.True(m.Pouch.Values.Sum() > 0, $"{m.Name} has an empty pouch"));
        Assert.True(s.KitsGiven);
        // Far from spawn and hidden
        var spawn = W.DefaultSpawnPosition.XYZ;
        Assert.True(Math.Sqrt((s.Holding.X - spawn.X) * (s.Holding.X - spawn.X) + (s.Holding.Z - spawn.Z) * (s.Holding.Z - spawn.Z)) > 1000);
    }

    [AtlasScenario]
    public async Task A_cell_mage_appears_near_a_player_with_name_and_pouch()
    {
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        Assert.NotNull(m);
        Assert.Equal(body.EntityId, m.EntityId);
        Assert.Equal(m.Name, body.GetBehavior<EntityBehaviorNameTag>()?.DisplayName);
        Assert.Equal(m.Pouch.Values.Sum(), body.CountPouch().Values.Sum());
        Assert.NotEmpty(RuneloreApi.KnownSpells(body));
    }

    [AtlasScenario]
    public async Task A_mage_casts_with_runes_from_the_pouch_and_cannot_without()
    {
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        RuneloreApi.Learn(body, "arcanemissile");
        body.LoadPouch(new Dictionary<string, int> { ["runelore:rune-balance"] = 3 });
        body.Attributes.SetLong(RuneloreApi.NextCastKey, 0); // a test needn't wait out the last scenario's cooldown
        Assert.True(RuneloreApi.TryCast(body, "arcanemissile", out var why), why);
        Assert.Equal(2, body.CountPouch().GetValueOrDefault("runelore:rune-balance"));

        body.LoadPouch(new Dictionary<string, int>());
        body.Attributes.SetLong(RuneloreApi.NextCastKey, 0); // a test needn't wait out the last scenario's cooldown
        Assert.False(RuneloreApi.TryCast(body, "arcanemissile", out why));
        Assert.Equal("reagents", why);
        body.LoadPouch(m.Pouch);
    }

    [AtlasScenario]
    public async Task The_right_words_get_the_answer_and_the_sign()
    {
        var player = await Watcher();
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        var cell = Sys.Brain!.S.CellOf(m);
        Assert.NotNull(cell);
        await player.TeleportTo(body.Pos.AsBlockPos.AddCopy(2, 0, 0));
        await World.Ticks(5);
        player.Client.Clear();
        await player.Say(cell!.Phrase.Challenge);
        await World.Until(() => player.Client.ChatLines().Any(l => l.Contains(cell.Phrase.Response)), 300);
        Assert.Contains(player.Player.PlayerUID, Sys.Brain.S.Friends.Keys);
        Assert.True(RuneloreApi.IsAlly(body, player.Entity));
    }

    [AtlasScenario]
    public async Task A_slain_mage_drops_the_pouch_and_the_guild_knows()
    {
        var player = await Watcher();
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        int runes = body.CountPouch().Values.Sum();
        var where = body.Pos.XYZ;
        body.Die(EnumDespawnReason.Death, new DamageSource { Source = EnumDamageSource.Player, SourceEntity = player.Entity, CauseEntity = player.Entity, Type = EnumDamageType.SlashingAttack });
        await World.Ticks(5);
        Assert.Equal(MageStatus.Dead, m.Status);
        Assert.Empty(m.Pouch);
        int Dropped() => SW.LoadedEntities.Values.OfType<EntityItem>().Where(e => e.Alive && e.Pos.XYZ.DistanceTo(where) < 8 && e.Itemstack?.Collectible?.Code?.Domain == "runelore").Sum(e => e.Itemstack.StackSize);
        await World.Until(() => Dropped() >= runes, 200);
        Assert.Equal(runes, Dropped());
        Assert.Contains(Sys.Brain!.S.Log, e => e.Kind == "died" && e.MageId == m.Id);
    }

    [AtlasScenario]
    public async Task Days_pass_and_the_council_keeps_its_seats()
    {
        await Founded();
        // A separate Guild with the same rules, so the live one's cells keep their homes for the other scenarios
        var guild = new Guild(new GuildState { Seed = 7 }, Sys.Config.Guild);
        guild.Found(new V3(3000, 100, 3000), new List<Settlement>());
        var known = new List<Settlement> { new() { Id = 99, Name = "Testford", Center = new V3(0, 100, 0), Ruler = "order", Inquisition = 1, Children = 6 } };
        for (int i = 0; i < 60; i++) guild.Tick(known);
        Assert.Equal(guild.S.Seats, guild.S.Council.Count);
        var r = await World.ExecuteCommand("/magesguild status");
        Assert.True(r.Ok, r.Message);
    }

    [AtlasScenario]
    public async Task A_lantern_mage_heals_a_hurt_player_with_a_real_spell()
    {
        var player = await Watcher();
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        m.Alignment = 0.8;
        m.Suspicion = 0;
        RuneloreApi.Learn(body, "healother");
        var kit = new Dictionary<string, int> { ["runelore:rune-water"] = 12, ["runelore:rune-air"] = 4, ["runelore:rune-alpha"] = 2 };
        m.Pouch = kit;
        body.LoadPouch(kit);
        await player.TeleportTo(body.Pos.AsBlockPos.AddCopy(4, 0, 0));
        var hp = player.Entity.GetBehavior<EntityBehaviorHealth>()!;
        hp.Health = hp.MaxHealth * 0.4f;
        float before = hp.Health;
        body.Attributes.SetLong(RuneloreApi.NextCastKey, 0);
        m.LastDeed = Deed.Heal;
        await World.Until(() => hp.Health > before + 0.5f, 1500);
        Assert.True(body.CountPouch().GetValueOrDefault("runelore:rune-water") < 12, "healing spent no runes");
    }

    static Vec3d Ground(IWorldAccessor w, double x, double z) => new(x, w.BlockAccessor.GetTerrainMapheightAt(new BlockPos((int)x, 0, (int)z)) + 1, z);

    [AtlasScenario]
    public async Task A_portal_carries_a_player_to_the_far_side_and_its_caster_closes_it()
    {
        var player = await Watcher();
        var body = await SomeBody();
        RuneloreApi.Learn(body, "portal");
        body.LoadPouch(new Dictionary<string, int> { ["runelore:rune-air"] = 8, ["runelore:rune-balance"] = 6, ["runelore:rune-epsilon"] = 1 });
        var far = body.Pos.XYZ.AddCopy(160, 0, 0);
        RuneloreApi.SetAnchor(body, far);
        body.Attributes.SetLong(RuneloreApi.NextCastKey, 0); // a test needn't wait out the last scenario's cooldown
        Assert.True(RuneloreApi.TryCast(body, "portal", out var why), why);
        await World.Until(() => RuneloreApi.OpenPortalEnds(body) != null, 600);
        Assert.Empty(body.CountPouch());
        var (near, farEnd) = RuneloreApi.OpenPortalEnds(body)!.Value;
        Assert.True(farEnd.HorizontalSquareDistanceTo(far) < 4, $"far end at {farEnd}, wanted {far}");

        await player.TeleportTo(near.AsBlockPos);
        await World.Until(() => player.Entity.Pos.XYZ.HorizontalSquareDistanceTo(farEnd) < 9, 300);

        Assert.True(RuneloreApi.ClosePortal(body));
        await World.Ticks(10);
        Assert.False(RuneloreApi.HasOpenPortal(body));
        Assert.DoesNotContain(SW.LoadedEntities.Values, e => e.Code.Path == "portal" && e.Alive);
        body.LoadPouch(Sys.RecordOf(body)!.Pouch);
    }

    [AtlasScenario]
    public async Task Teleport_costs_runes_and_takes_the_caster_to_their_anchor()
    {
        var body = await SomeBody();
        RuneloreApi.Learn(body, "teleport");
        body.LoadPouch(new Dictionary<string, int> { ["runelore:rune-air"] = 6, ["runelore:rune-balance"] = 4, ["runelore:rune-epsilon"] = 1 });
        var to = Ground(W, body.Pos.X - 200, body.Pos.Z);
        RuneloreApi.SetAnchor(body, to);
        body.Attributes.SetLong(RuneloreApi.NextCastKey, 0); // a test needn't wait out the last scenario's cooldown
        Assert.True(RuneloreApi.TryCast(body, "teleport", out var why), why);
        await World.Until(() => body.Pos.XYZ.HorizontalSquareDistanceTo(to) < 4, 300);
        Assert.Empty(body.CountPouch());
        body.LoadPouch(Sys.RecordOf(body)!.Pouch);
    }

    [AtlasScenario]
    public async Task An_unseen_mage_with_far_to_go_teleports_and_a_watched_one_walks()
    {
        var player = await Watcher();
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        RuneloreApi.Learn(body, "teleport");
        var kit = new Dictionary<string, int> { ["runelore:rune-air"] = 12, ["runelore:rune-balance"] = 8, ["runelore:rune-epsilon"] = 2 };
        m.Pouch = new Dictionary<string, int>(kit);
        body.LoadPouch(kit);
        var start = body.Pos.XYZ;

        // Watched: the mage starts walking to the holding, no magic
        await player.TeleportTo(body.Pos.AsBlockPos.AddCopy(5, 0, 0));
        m.LastDeed = Deed.Flee;
        await World.Ticks(150);
        Assert.Equal(12, body.CountPouch().GetValueOrDefault("runelore:rune-air"));

        // Unseen: gone by teleport, runes spent
        await player.TeleportTo(new BlockPos((int)start.X + 300, (int)start.Y, (int)start.Z, 0));
        var holding = Sys.HoldingPos()!;
        await World.Until(() => body.Pos.XYZ.HorizontalSquareDistanceTo(holding) < 20 * 20, 1500);
        Assert.True(body.CountPouch().GetValueOrDefault("runelore:rune-air") < 12, "it got there without spending runes");
        await player.TeleportTo(W.DefaultSpawnPosition.AsBlockPos);
    }

    [AtlasScenario]
    public async Task A_mage_makes_runes_from_stones_branches_and_a_log_at_an_altar_it_built()
    {
        var player = await Watcher();
        var body = await SomeBody();
        var m = Sys.RecordOf(body)!;
        var cfg = Sys.Config;
        cfg.StrokeSeconds = 0.01f; // knapping strokes as fast as the server ticks; the work is the same
        cfg.RuneTarget = 16;
        // Water, air and alpha already stocked, so the earth rune is the one it lacks
        var kit = new Dictionary<string, int> { ["runelore:rune-water"] = 16, ["runelore:rune-air"] = 16, ["runelore:rune-alpha"] = 16 };
        m.Pouch = new Dictionary<string, int>(kit);
        body.LoadPouch(kit);
        m.LastDeed = Deed.Live;
        await World.ExecuteCommand("/time set day");

        // The land beside the mage: loose stones, a tree trunk, branchy leaves
        var ba = W.BlockAccessor;
        Block B(string code) => W.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);
        var stones = W.Blocks.First(b => b.Code?.Path.StartsWith("loosestones-") == true && b.Code.Domain == "game" && b.Drops?.Any(d => d.ResolvedItemstack?.Collectible.Code.Path.StartsWith("stone-") == true) == true);
        var log = W.Blocks.First(b => b.Code?.Path.StartsWith("log-grown-") == true && b.Code.Domain == "game");
        var leaves = W.Blocks.First(b => b.Code?.Path.StartsWith("leavesbranchy-grown-") == true && b.Code.Domain == "game");
        var at = body.Pos.AsBlockPos;
        BlockPos Ground(int dx, int dz) { var p = at.AddCopy(dx, 0, dz); p.Y = ba.GetTerrainMapheightAt(p) + 1; return p; }
        for (int i = 0; i < 8; i++) ba.SetBlock(stones.BlockId, Ground(3 + i % 4, -3 + i / 4));
        var trunk = Ground(-4, 2);
        ba.SetBlock(log.BlockId, trunk);
        for (int i = 0; i < 12; i++) ba.SetBlock(leaves.BlockId, Ground(-6 - i % 3, -2 + i / 3));
        await player.TeleportTo(at.AddCopy(0, 0, 12));

        await World.Until(() => body.Count("runelore:rune-earth") > 0, 6000);
        Assert.True(body.Count("runelore:runewand-*") > 0, "no wand");
    }
}
