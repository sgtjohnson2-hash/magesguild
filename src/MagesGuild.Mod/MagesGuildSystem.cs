using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using MagesGuild.Core;
using Newtonsoft.Json;
using runelore;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using CoreFaction = MagesGuild.Core.Faction;

namespace MagesGuild.Mod;

/// <summary>
/// Runs the Guild on the server: one brain tick per game day, settlements read from the world (and the Holy Order
/// if present), mage bodies spawned where their records say they live, local-chat pass-phrases, and reports back
/// to the brain about deaths and deeds.
/// </summary>
public sealed class MagesGuildSystem : ModSystem
{
    public const string StateKey = "magesguild-state";
    public const string MageCode = "magesguild:mage";

    public static MagesGuildSystem Instance { get; private set; }

    ICoreServerAPI sapi;
    public MagesGuildConfig Config { get; private set; } = new();
    public Guild Brain { get; private set; }
    GuildState S => Brain?.S;
    int lastDay = -1;
    readonly Random rng = new();
    List<Settlement> settlements = new();
    readonly Dictionary<long, double> lastSaidMs = new();

    public override void Start(ICoreAPI api)
    {
        api.RegisterEntity("EntityMage", typeof(EntityMage));
        api.RegisterEntityBehaviorClass("magesguild.physics", typeof(EntityBehaviorMagePhysics));
        AiTaskRegistry.Register<AiTaskMageLife>("magesguild-life");
    }

    public override bool ShouldLoad(EnumAppSide forSide) => true;

    public override void StartServerSide(ICoreServerAPI api)
    {
        Instance = this;
        sapi = api;
        try
        {
            Config = api.LoadModConfig<MagesGuildConfig>("magesguild.json") ?? new MagesGuildConfig();
        }
        catch (Exception e)
        {
            api.Logger.Error("[MagesGuild] Bad ModConfig/magesguild.json, using defaults: {0}", e.Message);
            Config = new MagesGuildConfig();
        }
        api.StoreModConfig(Config, "magesguild.json");

        api.Event.SaveGameLoaded += Load;
        api.Event.GameWorldSave += Save;
        api.Event.OnEntityDeath += OnEntityDeath;
        api.Event.OnEntityLoaded += OnEntityLoaded;
        api.Event.PlayerChat += OnPlayerChat;
        api.Event.RegisterGameTickListener(OnTick, 5000, 3000);

        RuneloreApi.ReagentSources.Add(caster => caster is EntityMage m ? m.Pouch : null);
        RuneloreApi.AllyResolvers.Add(IsAllyOf);
        RegisterCommands(api);
    }

    public override void Dispose()
    {
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------ save / load

    static readonly JsonSerializerSettings Json = new() { NullValueHandling = NullValueHandling.Ignore, ObjectCreationHandling = ObjectCreationHandling.Replace };

    void Load()
    {
        GuildState st = null;
        try
        {
            var data = sapi.WorldManager.SaveGame.GetData(StateKey);
            if (data != null) st = JsonConvert.DeserializeObject<GuildState>(Encoding.UTF8.GetString(data), Json);
        }
        catch (Exception e) { sapi.Logger.Error("[MagesGuild] Could not read the Guild's state: {0}", e); }
        Brain = new Guild(st ?? new GuildState(), Config.Guild);
        Brain.OnEvent += OnGuildEvent;
        lastDay = (int)sapi.World.Calendar.TotalDays;
    }

    void Save()
    {
        if (S == null) return;
        foreach (var e in LoadedMages()) Track(e);
        sapi.WorldManager.SaveGame.StoreData(StateKey, Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(S, Json)));
    }

    void OnGuildEvent(GuildEvent e)
    {
        sapi.Logger.Notification("[MagesGuild] day {0}: {1}", e.Day, e.Text);
        if (Config.AnnounceEvents) sapi.BroadcastMessageToAllGroups($"<i>{e.Text}</i>", EnumChatType.Notification);
    }

    // ------------------------------------------------------------------ the day

    // ------------------------------------------------------------------ shared load governor (published by the Holy Order)

    /// <summary>
    /// The server's shared load governor, if a mod publishes one (holyorder 0.8+): our share of headroom, 0..1.
    /// Without one, a local guess from this tick's own cost.
    /// </summary>
    public double Share
    {
        get
        {
            if (sapi?.ObjectCache != null && sapi.ObjectCache.TryGetValue("holyorder.governor.share", out var f) && f is System.Func<string, double> share)
            {
                try { return Math.Clamp(share("magesguild"), 0, 1); } catch { }
            }
            return localShare;
        }
    }
    double localShare = 1;

    /// <summary>Tell the governor what we spent (ms); summed per second over there.</summary>
    public void Spent(double ms)
    {
        if (sapi?.ObjectCache != null && sapi.ObjectCache.TryGetValue("holyorder.governor.report", out var f) && f is System.Action<string, double> report)
        {
            try { report("magesguild", ms); } catch { }
        }
    }

    void OnTick(float dt)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try { Tick5s(); }
        finally
        {
            double ms = sw.Elapsed.TotalMilliseconds;
            Spent(ms);
            localShare = ms > 20 ? 0.5 : 1;
        }
    }

    void Tick5s()
    {
        if (Brain == null) return;
        int today = (int)sapi.World.Calendar.TotalDays;
        if (today != lastDay)
        {
            int days = Math.Clamp(today - lastDay, 0, 30);
            lastDay = today;
            settlements = ReadSettlements();
            if (!S.Founded && Config.AutoFound && sapi.World.Calendar.TotalDays >= Config.FoundAfterDays) Found(null);
            if (S.Founded)
                for (int i = 0; i < days; i++) Brain.Tick(settlements);
            foreach (var e in LoadedMages()) Learn(e, RecordOf(e));
        }
        if (S.Founded) Bodies();
    }

    public void Found(Vec3d holdingAt)
    {
        if (S.Founded) return;
        settlements = ReadSettlements();
        var spawn = sapi.World.DefaultSpawnPosition.XYZ;
        if (holdingAt == null)
        {
            double a = rng.NextDouble() * Math.PI * 2, r = Config.HoldingDistance + (rng.NextDouble() * 2 - 1) * Config.HoldingSpread;
            // Away from every settlement too, if one lies that way
            for (int tries = 0; tries < 12; tries++)
            {
                var c = new V3(spawn.X + Math.Cos(a) * r, 0, spawn.Z + Math.Sin(a) * r);
                if (settlements.All(s => s.Center.HorizontalDistanceTo(c) > Config.HoldingDistance * 0.5)) break;
                a += Math.PI / 6;
            }
            holdingAt = new Vec3d(spawn.X + Math.Cos(a) * r, 0, spawn.Z + Math.Sin(a) * r);
        }
        Brain.Found(new V3(holdingAt.X, holdingAt.Y, holdingAt.Z), settlements);
        // The one-time founding pouch (config FoundingPouch): what each founding mage brings into the world. Never again.
        if (!S.KitsGiven)
        {
            foreach (var m in S.Mages)
                if (Config.FoundingPouch.TryGetValue(m.Faction.ToString(), out var kit)) m.Pouch = new Dictionary<string, int>(kit);
            S.KitsGiven = true;
        }
    }

    // ------------------------------------------------------------------ settlements

    List<Settlement> ReadSettlements()
    {
        var list = new List<Settlement>();
        if (Config.SpawnIsSettlement)
        {
            var sp = sapi.World.DefaultSpawnPosition.XYZ;
            list.Add(new Settlement { Id = IdFor("spawn"), Name = "the gathering at spawn", Center = new V3(sp.X, sp.Y, sp.Z), Ruler = "none", Inquisition = Config.SpawnInquisition, Children = 2 });
        }
        if (Config.ReadHolyOrder) list.AddRange(HolyOrderRealms());
        if (S != null) list.AddRange(S.ExtraSettlements);
        return list;
    }

    int IdFor(string key)
    {
        if (S == null) return key.GetHashCode() & 0xffff;
        if (!S.SettlementKeys.TryGetValue(key, out int id))
        {
            id = S.SettlementKeys.Count == 0 ? 1 : S.SettlementKeys.Values.Max() + 1;
            S.SettlementKeys[key] = id;
        }
        return id;
    }

    ModSystem holy;
    FieldInfo holyOrderField, holyKingdomsField;
    bool holyLooked;

    ModSystem Holy()
    {
        if (holyLooked) return holy;
        holyLooked = true;
        holy = sapi.ModLoader.Systems.FirstOrDefault(s => s.GetType().FullName == "HolyOrder.Mod.HolyOrderSystem");
        if (holy != null)
        {
            var t = holy.GetType();
            holyOrderField = t.GetField("order", BindingFlags.NonPublic | BindingFlags.Instance);
            holyKingdomsField = t.GetField("kingdoms", BindingFlags.NonPublic | BindingFlags.Instance);
            sapi.Logger.Notification("[MagesGuild] Holy Order found: reading its realms as settlements.");
        }
        return holy;
    }

    static object Get(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (p != null) return p.GetValue(o);
        return t.GetField(name, BindingFlags.Public | BindingFlags.Instance)?.GetValue(o);
    }

    IEnumerable<object> HolyFactions()
    {
        if (Holy() == null) yield break;
        var order = holyOrderField?.GetValue(holy);
        if (order != null) yield return order;
        if (holyKingdomsField?.GetValue(holy) is IEnumerable ks) foreach (var k in ks) if (k != null) yield return k;
    }

    List<Settlement> HolyOrderRealms()
    {
        var list = new List<Settlement>();
        try
        {
            foreach (var f in HolyFactions())
            {
                var st = Get(f, "State");
                var home = Get(st, "Home");
                if (st == null || home == null) continue;
                string name = Get(st, "Name") as string ?? "a realm";
                string polity = Get(st, "Polity") as string ?? "order";
                bool tolerant = Get(Get(st, "Rule"), "WelcomesStrangers") is true;
                int children = 0;
                if (Get(st, "Knights") is IDictionary knights)
                    foreach (var p in knights.Values) if (Get(p, "Adult") is false) children++;
                double inq = polity == "order" ? Config.OrderInquisition : tolerant ? Config.TolerantInquisition : polity == "commune" ? Config.CommuneInquisition : Config.KingdomInquisition;
                list.Add(new Settlement
                {
                    Id = IdFor("holyorder:" + polity + ":" + name),
                    Name = name,
                    Center = new V3(Convert.ToDouble(Get(home, "X")), Convert.ToDouble(Get(home, "Y")), Convert.ToDouble(Get(home, "Z"))),
                    Ruler = polity == "order" ? "order" : polity + ":" + name,
                    Tolerant = tolerant,
                    Inquisition = inq,
                    Children = children,
                });
            }
        }
        catch (Exception e) { sapi.Logger.Warning("[MagesGuild] Could not read Holy Order realms: {0}", e.Message); }
        return list;
    }

    /// <summary>One of the Order's people (not a rebel kingdom's or a commune's).</summary>
    public bool IsOrder(Entity e)
    {
        if (e == null || e is EntityMage || !Config.OrderDomains.Contains(e.Code?.Domain)) return false;
        if (Holy() == null) return true;
        try
        {
            var f = holy.GetType().GetMethod("FactionOf")?.Invoke(holy, new object[] { e.EntityId });
            return f == null || f == holyOrderField?.GetValue(holy);
        }
        catch { return true; }
    }

    // ------------------------------------------------------------------ bodies

    public Mage RecordOf(EntityMage e) => e == null || S == null ? null : S.Get(e.MageId);

    IEnumerable<EntityMage> LoadedMages() => sapi.World.LoadedEntities.Values.OfType<EntityMage>().Where(e => e.Alive);

    public Vec3d HoldingPos() => S == null ? null : new Vec3d(S.Holding.X, S.Holding.Y, S.Holding.Z);

    public Vec3d HomeOf(Mage m)
    {
        if (S == null) return null;
        if (m.Status == MageStatus.Exiled && m.LastPos is V3 lp) return new Vec3d(lp.X, lp.Y, lp.Z);
        V3 h = S.CellOf(m)?.Home ?? (m.SettlementId is int sid ? settlements.FirstOrDefault(s => s.Id == sid)?.Center ?? S.Holding : S.Holding);
        return new Vec3d(h.X, h.Y, h.Z);
    }

    bool PlayerWithin(Vec3d pos, double range) =>
        sapi.World.AllOnlinePlayers.Any(p => p.Entity != null && p.Entity.Pos.XYZ.HorizontalSquareDistanceTo(pos) < range * range);

    bool Loaded(Vec3d pos) => sapi.World.BlockAccessor.GetChunkAtBlockPos(pos.AsBlockPos) != null;

    /// <summary>Chunk columns held loaded for mages on the road, so they keep walking (or casting) with nobody near.</summary>
    readonly HashSet<long> roadColumns = new();

    /// <summary>A body has somewhere to be: home is far, or it hunts or flees.</summary>
    public bool Travelling(Mage m, Vec3d bodyAt)
    {
        var home = HomeOf(m);
        return m.LastDeed is Deed.Hunt or Deed.Flee || (home != null && bodyAt.HorizontalSquareDistanceTo(home) > 40 * 40);
    }

    void Bodies()
    {
        // One body per mage. A second loaded copy (the game warned of a duplicate, or an old save) is put away
        var byId = new Dictionary<long, EntityMage>();
        foreach (var g in LoadedMages().GroupBy(e => e.MageId))
        {
            var rec = S.Get(g.Key);
            var keep = g.FirstOrDefault(e => rec?.EntityId == e.EntityId) ?? g.First();
            byId[g.Key] = keep;
            foreach (var extra in g.Where(e => e != keep))
            {
                sapi.Logger.Warning("[MagesGuild] {0} had two bodies (ids {1} and {2}); removing the second", rec?.Name ?? g.Key.ToString(), keep.EntityId, extra.EntityId);
                extra.Die(EnumDespawnReason.Removed);
            }
        }
        var wantColumns = new HashSet<long>();
        sapi.ObjectCache["magesguild.heldColumns"] = roadColumns; // live view, same key, for other mods to check before they unload one
        foreach (var m in S.Mages)
        {
            byId.TryGetValue(m.Id, out var body);
            bool living = m.Active || m.Status == MageStatus.Exiled;
            if (body != null)
            {
                if (!living) { body.Die(EnumDespawnReason.Removed); m.EntityId = null; continue; }
                Track(body);
                if (Travelling(m, body.Pos.XYZ)) HoldAround(body.Pos.XYZ, wantColumns);
                continue;
            }
            if (!living) continue;
            if (m.EntityId != null && m.LastPos is V3 last)
            {
                // The body exists, frozen in an unloaded chunk. If it has somewhere to be, wake its chunk so it goes there
                var at0 = new Vec3d(last.X, last.Y, last.Z);
                if (Travelling(m, at0)) HoldAround(at0, wantColumns);
                continue;
            }
            // No body yet (a founder, or a newly gifted apprentice): it comes into the world at home
            var at = HomeOf(m);
            if (at == null) continue;
            if (Share < 0.2) continue; // the server is struggling: new bodies can wait
            if (!Loaded(at)) { sapi.WorldManager.LoadChunkColumnPriority((int)at.X / GlobalConstants.ChunkSize, (int)at.Z / GlobalConstants.ChunkSize); continue; }
            SpawnBody(m, at);
        }
        // Let go of road columns nobody needs any more (unless a player is there; then the game keeps them anyway)
        foreach (var key in roadColumns.Where(k => !wantColumns.Contains(k)).ToList())
        {
            roadColumns.Remove(key);
            int cx = (int)(key >> 32), cz = (int)(uint)key;
            var center = new Vec3d(cx * GlobalConstants.ChunkSize + 16, 0, cz * GlobalConstants.ChunkSize + 16);
            // UnloadChunkColumn also drops the column from every other mod's force-loaded set: leave alone any
            // column another mod still holds (the Holy Order's raids, wyrmbond lairs)
            if (!PlayerWithin(center, 160) && !HeldByOthers(key)) sapi.WorldManager.UnloadChunkColumn(cx, cz);
        }
    }

    static readonly string[] OtherHolders = { "holyorder.heldColumns", "wyrmbond.heldColumns" };

    /// <summary>Is this column (key (long)cx &lt;&lt; 32 | (uint)cz) held loaded by another mod, per its ObjectCache set?</summary>
    bool HeldByOthers(long key)
    {
        foreach (var k in OtherHolders)
            if (sapi.ObjectCache.TryGetValue(k, out var o) && o is ICollection<long> held)
                try { if (held.Contains(key)) return true; } catch { return true; } // being changed under us: play safe
        return false;
    }

    void HoldAround(Vec3d at, HashSet<long> want)
    {
        int cs = GlobalConstants.ChunkSize, cx = (int)at.X / cs, cz = (int)at.Z / cs;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                long key = ((long)(cx + dx) << 32) | (uint)(cz + dz);
                want.Add(key);
                if (roadColumns.Add(key)) sapi.WorldManager.LoadChunkColumnPriority(cx + dx, cz + dz, new ChunkLoadOptions { KeepLoaded = true });
            }
    }

    public bool PlayerNear(Vec3d pos) => PlayerWithin(pos, Config.UnseenRange);

    /// <summary>Where a mage is headed now (for parties: same destination, within a few dozen blocks).</summary>
    Vec3d DestinationOf(Mage m, EntityMage body)
    {
        if (m.LastDeed == Deed.Flee) return HoldingPos();
        if (m.LastDeed == Deed.Hunt) return QuarryOf(m)?.Pos.XYZ ?? LastSeenQuarry(m);
        return Travelling(m, body.Pos.XYZ) ? HomeOf(m) : null;
    }

    /// <summary>Other Guild mages near this one who are going to the same place.</summary>
    public IEnumerable<EntityMage> Companions(EntityMage me, Vec3d dest) =>
        sapi.World.GetEntitiesAround(me.Pos.XYZ, 16, 6, e => e is EntityMage o && o != me && o.Alive).OfType<EntityMage>()
            .Where(o => RecordOf(o) is Mage om && om.Status != MageStatus.Exiled && DestinationOf(om, o) is Vec3d od && od.HorizontalDistanceTo(dest) < 40);

    /// <summary>An open portal of a fellow mage nearby whose far side lies near the destination: its near door.</summary>
    public Vec3d FellowPortal(EntityMage me, Vec3d dest)
    {
        foreach (var o in sapi.World.GetEntitiesAround(me.Pos.XYZ, 20, 8, e => e is EntityMage o && o != me && o.Alive).OfType<EntityMage>())
        {
            if (RuneloreApi.OpenPortalEnds(o) is not (Vec3d near, Vec3d far)) continue;
            if (far.HorizontalDistanceTo(dest) < 40 && me.Pos.XYZ.HorizontalDistanceTo(far) > 8) return near;
        }
        return null;
    }

    public void Travelled(Mage m, string how) { if (Config.Debug) sapi.Logger.Notification("[MagesGuild] {0} travels by {1}", m.Name, how); }

    void SpawnBody(Mage m, Vec3d near)
    {
        var type = sapi.World.GetEntityType(new AssetLocation(MageCode + (m.Female ? "-female" : "-male")));
        if (type == null) { sapi.Logger.Error("[MagesGuild] Entity type {0} not found", MageCode); return; }
        var pos = near.Clone();
        // Not in the open middle of things: a few blocks off, on the ground
        double a = rng.NextDouble() * Math.PI * 2, r = 3 + rng.NextDouble() * 6;
        pos.Add(Math.Cos(a) * r, 0, Math.Sin(a) * r);
        pos.Y = sapi.World.BlockAccessor.GetTerrainMapheightAt(pos.AsBlockPos) + 1;
        var e = (EntityMage)sapi.World.ClassRegistry.CreateEntity(type);
        e.MageId = m.Id;
        e.Pos.SetPos(pos);
        e.Pos.SetFrom(e.Pos);
        sapi.World.SpawnEntity(e);
        m.EntityId = e.EntityId;
        e.GetBehavior<EntityBehaviorNameTag>()?.SetName(m.Name);
        e.LoadPouch(m.Pouch);
        Learn(e, m);
        Track(e);
        if (Config.Debug) sapi.Logger.Notification("[MagesGuild] {0} appears at {1}", m.Name, pos);
    }

    void OnEntityLoaded(Entity entity)
    {
        if (entity is not EntityMage e || S == null) return;
        var m = RecordOf(e);
        // A stale body (the mage died, or lives elsewhere now with another body): it leaves
        if (m == null || !(m.Active || m.Status == MageStatus.Exiled) || (m.EntityId != null && m.EntityId != e.EntityId))
        {
            sapi.Event.EnqueueMainThreadTask(() => { if (e.Alive) e.Die(EnumDespawnReason.Removed); }, "magesguild-stale");
            return;
        }
        m.EntityId = e.EntityId;
        e.LoadPouch(m.Pouch);
    }

    void Track(EntityMage e)
    {
        var m = RecordOf(e);
        if (m == null) return;
        m.LastPos = new V3(e.Pos.X, e.Pos.Y, e.Pos.Z);
        e.WatchedAttributes.SetBool(EntityMage.ExposedKey, m.Status == MageStatus.Exposed);
        e.WatchedAttributes.SetString(EntityMage.FactionKey, m.Faction.ToString());
        Brain.ReportSighting(m.Id, m.LastPos.Value);
        Brain.ReportTaint(m.Id, RuneloreApi.GetTaint(e));
    }

    public void SyncPouch(EntityMage e)
    {
        if (RecordOf(e) is Mage m) m.Pouch = e.CountPouch();
    }

    /// <summary>Spells come with rank: knowledge is the one thing the Guild hands down freely.</summary>
    void Learn(EntityMage e, Mage m)
    {
        if (m == null || !Config.Spellbooks.TryGetValue(m.Faction.ToString(), out var book)) return;
        for (int r = 0; r <= (int)m.Rank && r < book.Length; r++)
            foreach (var code in book[r]) RuneloreApi.Learn(e, code);
    }

    // ------------------------------------------------------------------ what the AI asks

    public void Crafted(EntityMage e, string what)
    {
        if (Config.Debug && RecordOf(e) is Mage m) sapi.Logger.Notification("[MagesGuild] {0} made {1}", m.Name, what);
    }

    public void Did(Mage m, Deed deed) => Brain.ReportDeed(m.Id, deed);

    public bool IsExile(Entity e) => e is EntityMage em && RecordOf(em)?.Status == MageStatus.Exiled;

    public bool MeetingTonight(Mage m, out Vec3d spot)
    {
        spot = null;
        if (S.CellOf(m) is not Cell c || c.LastMeetingDay != S.Day) return false;
        spot = new Vec3d(c.MeetingSpot.X, c.MeetingSpot.Y, c.MeetingSpot.Z);
        spot.Y = sapi.World.BlockAccessor.GetTerrainMapheightAt(spot.AsBlockPos) + 1;
        return true;
    }

    public Vec3d DropFor(Mage m)
    {
        if (S.CellOf(m) is not Cell c || c.Drops.Count == 0) return null;
        var d = c.Drops[(int)(m.Id % c.Drops.Count)].Pos;
        var v = new Vec3d(d.X, 0, d.Z);
        v.Y = sapi.World.BlockAccessor.GetTerrainMapheightAt(v.AsBlockPos) + 1;
        return v;
    }

    Hunt HuntOf(Mage hunter) => S.Hunts.FirstOrDefault(h => !h.Closed && h.Hunters.Contains(hunter.Id));

    public Entity QuarryOf(Mage hunter)
    {
        var h = HuntOf(hunter);
        if (h == null || S.Get(h.TargetId) is not Mage q || q.EntityId is not long id) return null;
        return sapi.World.GetEntityById(id);
    }

    public Vec3d LastSeenQuarry(Mage hunter) => HuntOf(hunter)?.LastKnown is V3 v ? new Vec3d(v.X, v.Y, v.Z) : null;

    bool? IsAllyOf(Entity caster, Entity other)
    {
        if (S == null) return null;
        Mage a = caster is EntityMage ea ? RecordOf(ea) : null, b = other is EntityMage eb ? RecordOf(eb) : null;
        if (a != null && b != null)
        {
            // An exile has no friends in the Guild, and the Guild none in an exile
            if (a.Status == MageStatus.Exiled || b.Status == MageStatus.Exiled) return false;
            return true;
        }
        var mage = a ?? b;
        var player = (caster as EntityPlayer ?? other as EntityPlayer)?.PlayerUID;
        if (mage != null && player != null && mage.CellId is int cid && S.Friends.TryGetValue(player, out var cells) && cells.Contains(cid)) return true;
        return null;
    }

    // ------------------------------------------------------------------ death

    void OnEntityDeath(Entity entity, DamageSource src)
    {
        if (entity is not EntityMage e || S == null) return;
        var m = RecordOf(e);
        if (m == null) return;
        var killer = src?.GetCauseEntity();
        string cause = killer == null ? "dead of their wounds"
            : IsOrder(killer) ? "slain by the Order"
            : killer is EntityPlayer p ? $"killed by {p.Player?.PlayerName ?? "a stranger"}"
            : killer is EntityMage km && RecordOf(km) is Mage k ? $"killed by {k.Name}"
            : $"killed by {killer.Code?.Path ?? "something"}";
        // What the mage carried falls where they fell, for whoever finds it
        foreach (var slot in e.Pouch)
        {
            if (slot.Itemstack == null) continue;
            sapi.World.SpawnItemEntity(slot.Itemstack, e.Pos.XYZ);
            slot.Itemstack = null;
        }
        m.Pouch.Clear();
        m.EntityId = null;
        Brain.ReportDeath(m.Id, cause);
    }

    /// <summary>A friend of the cell hands the mage runes (right-click with runes in hand). Real items, from the player's hand.</summary>
    public bool TakeGift(EntityMage e, EntityPlayer from, ItemSlot slot)
    {
        var m = RecordOf(e);
        if (m == null || slot?.Itemstack == null || from?.Player == null) return false;
        string code = slot.Itemstack.Collectible.Code.ToString();
        if (!code.StartsWith("runelore:rune-")) return false;
        if (IsAllyOf(e, from) != true) { Say(e, "I've no use for those.", reply: true); return false; }
        int before = slot.StackSize;
        foreach (var s in e.Pouch)
        {
            if (slot.Itemstack == null) break;
            slot.TryPutInto(sapi.World, s, slot.StackSize);
        }
        slot.MarkDirty();
        int given = before - (slot.Itemstack?.StackSize ?? 0);
        if (given <= 0) return false;
        SyncPouch(e);
        Say(e, $"*tucks the {given} runes away* The Lantern remembers.", reply: true);
        return true;
    }

    // ------------------------------------------------------------------ chat

    public void Say(EntityMage e, string text, bool reply = false)
    {
        string name = RecordOf(e)?.Name ?? "A stranger";
        double now = sapi.World.ElapsedMilliseconds;
        if (!reply && lastSaidMs.TryGetValue(e.EntityId, out var t) && now - t < 20000) return;
        lastSaidMs[e.EntityId] = now;
        foreach (var plr in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
            if (plr.Entity != null && plr.Entity.Pos.DistanceTo(e.Pos) < Config.TalkRange * 2)
                plr.SendMessage(GlobalConstants.GeneralChatGroup, $"<strong>{name}:</strong> {text}", EnumChatType.OthersMessage);
    }

    void OnPlayerChat(IServerPlayer byPlayer, int channelId, ref string message, ref string data, BoolRef consumed)
    {
        if (S == null || !S.Founded || byPlayer?.Entity == null) return;
        string text = System.Text.RegularExpressions.Regex.Replace(message ?? "", "<[^>]+>", "");
        if (text.StartsWith(byPlayer.PlayerName + ":")) text = text[(byPlayer.PlayerName.Length + 1)..];
        text = text.Trim();
        if (text.Length == 0 || text.StartsWith("/")) return;
        var near = LoadedMages().Where(e => e.Pos.DistanceTo(byPlayer.Entity.Pos) < Config.TalkRange).OrderBy(e => e.Pos.DistanceTo(byPlayer.Entity.Pos)).ToList();
        if (near.Count == 0) return;
        string uid = byPlayer.PlayerUID;

        // The challenge: only a member of the cell whose words they are answers, with the response and the sign
        if (Brain.CheckPhrase(text) is Cell cell)
        {
            var member = near.FirstOrDefault(e => RecordOf(e)?.CellId == cell.Id);
            if (member == null) return;
            if (!S.Friends.TryGetValue(uid, out var cells)) S.Friends[uid] = cells = new List<int>();
            if (!cells.Contains(cell.Id)) cells.Add(cell.Id);
            string resp = cell.Phrase.Response, sign = cell.Phrase.Sign;
            sapi.Event.RegisterCallback(_ => Say(member, $"{resp} *{sign}*", reply: true), 1200);
            return;
        }

        // A friend of the cell may ask where to meet or leave word
        var friendOf = S.Friends.GetValueOrDefault(uid);
        var speaker = near.FirstOrDefault(e => RecordOf(e) is Mage mm && mm.CellId is int c && friendOf?.Contains(c) == true);
        if (speaker == null) return;
        var m = RecordOf(speaker);
        var my = S.CellOf(m);
        string low = text.ToLowerInvariant();
        string answer = null;
        if (low.Contains("meet")) answer = $"We meet {my.MeetingHint}, every {Config.Guild.MeetingEveryDays} days, after dark. Come alone.";
        else if (low.Contains("drop") || low.Contains("message") || low.Contains("word"))
        {
            var d = my.Drops.FirstOrDefault();
            answer = d == null ? "We leave nothing written here." : $"Leave word {d.Hint}.{(d.Messages.Count > 0 ? " The last there said: " + d.Messages[^1] : "")}";
        }
        else if (low.Contains("council") || low.Contains("guild")) answer = $"The council sits far from here. Its word is {S.Stance switch { Stance.Hidden => "patience: stay hidden, do good where no one sees", Stance.ShadowWar => "quiet war against the Order", _ => "open war: the Order falls" }}.";
        else if (low.Contains("order") || low.Contains("knight")) answer = m.Faction == CoreFaction.Ember ? "Their day is ending. Help us end it." : "Keep your voice down. They have ears in every hall.";
        else if (low.Contains("rune")) answer = m.Pouch.Values.Sum() < 10 ? "Runes are scarce. If you have any to spare, put them in my hand." : "I have enough, for now.";
        if (answer != null) sapi.Event.RegisterCallback(_ => Say(speaker, answer, reply: true), 1000);
    }

    // ------------------------------------------------------------------ commands

    void RegisterCommands(ICoreServerAPI api)
    {
        var p = api.ChatCommands.Parsers;
        api.ChatCommands.Create("magesguild")
            .WithDescription("Mages Guild admin: status, log, mages, cells, found, addsettlement.")
            .RequiresPrivilege(Privilege.controlserver)
            .BeginSubCommand("status").HandleWith(_ => TextCommandResult.Success(Status())).EndSubCommand()
            .BeginSubCommand("log").WithArgs(p.OptionalInt("count", 15)).HandleWith(a =>
                TextCommandResult.Success(S == null ? "No Guild." : string.Join("\n", S.Log.TakeLast((int)a[0]).Select(e => $"day {e.Day}: {e.Text}")))).EndSubCommand()
            .BeginSubCommand("mages").HandleWith(_ => TextCommandResult.Success(S == null ? "No Guild." : string.Join("\n", S.Mages.Where(m => m.Status != MageStatus.Dead).Select(m =>
                $"{m.Name}: {m.Rank} {m.Faction} {m.Status}, {(m.CellId is int c ? S.Cells.FirstOrDefault(x => x.Id == c)?.Name : "holding")}, suspicion {m.Suspicion:0.00}, defiance {m.Defiance:0.0}, runes {m.Pouch.Values.Sum()}, {(m.EntityId != null ? "in the world" : "unseen")}, deed {m.LastDeed}")))).EndSubCommand()
            .BeginSubCommand("cells").HandleWith(_ => TextCommandResult.Success(S == null ? "No Guild." : string.Join("\n", S.Cells.Select(c =>
                $"{c.Name} in {settlements.FirstOrDefault(s => s.Id == c.SettlementId)?.Name ?? "?"}: {c.Members.Count} members, \"{c.Phrase.Challenge}\" / \"{c.Phrase.Response}\" *{c.Phrase.Sign}*, meets {c.MeetingHint}{(c.Compromised ? " (compromised)" : "")}")))).EndSubCommand()
            .BeginSubCommand("found").WithDescription("Found the Guild now; the holding at your position if 'here'.").WithArgs(p.OptionalWord("here")).HandleWith(a =>
            {
                if (S == null) return TextCommandResult.Error("Not loaded.");
                if (S.Founded) return TextCommandResult.Error("The Guild is already founded.");
                Vec3d at = (a[0] as string) == "here" && a.Caller.Entity != null ? a.Caller.Entity.Pos.XYZ : null;
                Found(at);
                return TextCommandResult.Success(Status());
            }).EndSubCommand()
            .BeginSubCommand("addsettlement").WithDescription("Mark your position as a settlement where mages can hide.").WithArgs(p.Word("name"), p.OptionalBool("tolerant")).HandleWith(a =>
            {
                if (S == null || a.Caller.Entity == null) return TextCommandResult.Error("Not loaded.");
                var pos = a.Caller.Entity.Pos;
                bool tol = a[1] is bool b && b;
                S.ExtraSettlements.Add(new Settlement { Id = IdFor("extra:" + a[0]), Name = (string)a[0], Center = new V3(pos.X, pos.Y, pos.Z), Ruler = "none", Tolerant = tol, Inquisition = tol ? Config.TolerantInquisition : Config.SpawnInquisition, Children = 3 });
                settlements = ReadSettlements();
                return TextCommandResult.Success($"{a[0]} is now a settlement ({(tol ? "tolerant" : "wary")}).");
            }).EndSubCommand();
    }

    string Status()
    {
        if (S == null) return "No Guild.";
        if (!S.Founded) return $"Not founded yet. {settlements.Count} settlements known.";
        var living = S.Mages.Where(m => m.Active || m.Status == MageStatus.Exiled).ToList();
        var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
        return $"Day {S.Day}. {S.HoldingName} at {S.Holding.X - spawn.X:0}, {S.Holding.Z - spawn.Z:0} (from spawn). Stance {S.Stance}, pressure {S.Pressure:0.00}, balance {Brain.Balance:+0.00;-0.00}.\n" +
               $"{living.Count} mages ({living.Count(m => m.Faction == CoreFaction.Lantern)} Lantern, {living.Count(m => m.Faction == CoreFaction.Grey)} Grey, {living.Count(m => m.Faction == CoreFaction.Ember)} Ember), {living.Count(m => m.EntityId != null)} in the world, {S.Cells.Count} cells, {S.Hunts.Count(h => !h.Closed)} hunts open, {S.Advisors.Count} seats at court.";
    }
}
