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
        await World.Until(() => SW.LoadedEntities.Values.OfType<EntityMage>().Any(e => e.Alive), 900);
        return SW.LoadedEntities.Values.OfType<EntityMage>().First(e => e.Alive);
    }

    [AtlasScenario]
    public void Content_loads()
    {
        Assert.NotNull(W.GetEntityType(new AssetLocation("magesguild:mage-male")));
        Assert.NotNull(W.GetEntityType(new AssetLocation("magesguild:mage-female")));
        Assert.NotNull(RuneloreApi.GetSpell(World.Api, "healother"));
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
        await World.Until(() => !RuneloreApi.IsOnCooldown(body), 200);
        Assert.True(RuneloreApi.TryCast(body, "arcanemissile", out var why), why);
        Assert.Equal(2, body.CountPouch().GetValueOrDefault("runelore:rune-balance"));

        body.LoadPouch(new Dictionary<string, int>());
        await World.Until(() => !RuneloreApi.IsOnCooldown(body), 200);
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
        m.LastDeed = Deed.Heal;
        await World.Until(() => hp.Health > before + 0.5f, 1500);
        Assert.True(body.CountPouch().GetValueOrDefault("runelore:rune-water") < 12, "healing spent no runes");
    }
}
