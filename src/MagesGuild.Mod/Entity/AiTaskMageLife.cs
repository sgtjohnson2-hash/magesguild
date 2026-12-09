using System;
using System.Linq;
using MagesGuild.Core;
using runelore;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace MagesGuild.Mod;

/// <summary>
/// The whole of a mage's waking life, as one long task: carry out the deed the Guild chose for today, for real.
/// Healing, cursing and killing are Runelore spells cast with runes from the pouch; walking is the game's path
/// finder. Nothing is conjured: a mage out of runes cannot cast, and one with no path stays put.
/// </summary>
public class AiTaskMageLife : AiTaskBase
{
    enum Doing { Idle, Walking, Casting }

    Doing doing;
    Vec3d goal;
    long nextThinkMs, nextCastMs;
    Entity target;
    Entity attacker;
    long attackedAtMs;
    float speed = 0.02f;

    public AiTaskMageLife(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
    {
        speed = taskConfig["movespeed"].AsFloat(0.02f);
    }

    static MagesGuildSystem Sys => MagesGuildSystem.Instance;
    EntityMage Me => entity as EntityMage;
    long Now => world.ElapsedMilliseconds;

    public override bool ShouldExecute() => Sys?.Brain != null && Me != null && Sys.RecordOf(Me) != null;

    public override void StartExecute()
    {
        base.StartExecute();
        doing = Doing.Idle;
        nextThinkMs = 0;
    }

    public override bool ContinueExecute(float dt)
    {
        var m = Sys?.RecordOf(Me);
        if (m == null || !entity.Alive) return false;
        bool moving = doing == Doing.Walking && pathTraverser.Active;
        if (moving && !entity.AnimManager.IsAnimationActive("walk")) entity.AnimManager.StartAnimation("walk");
        else if (!moving && entity.AnimManager.IsAnimationActive("walk")) entity.AnimManager.StopAnimation("walk");
        // Hands busy (knapping, harvesting, working the altar): keep at it
        if (attacker == null && craft != null && Me.MayCraft && craft.Work(dt)) return true;
        if (Now < nextThinkMs) return true;
        // Think less often when the server is loaded (shared governor), never less than every 4 s
        nextThinkMs = Now + (long)(1000 / Math.Max(0.25, Sys.Share)) + world.Rand.Next(500);
        var thinkWatch = System.Diagnostics.Stopwatch.StartNew();
        try { Think(m); } finally { Sys.Spent(thinkWatch.Elapsed.TotalMilliseconds); }
        return true;
    }

    void Think(Mage m)
    {

        // Someone hurt us: defend (or run, if the mage has nothing to fight with)
        if (attacker != null && attacker.Alive && Now - attackedAtMs < 30000 && attacker.Pos.DistanceTo(entity.Pos) < 32)
        {
            if (!TryStrike(m, attacker)) Away(attacker.Pos.XYZ);
            return;
        }
        attacker = null;

        switch (m.LastDeed)
        {
            case Deed.Hunt: DoHunt(m); break;
            case Deed.Flee: Travel(m, Sys.HoldingPos()); break;
            case Deed.Heal: if (!DoHeal(m)) Wander(m); break;
            case Deed.Ward: if (!Cast("ward", entity)) Wander(m); else m.LastDeed = Deed.Live; break;
            case Deed.Curse:
            case Deed.Sabotage: if (!DoCurse(m)) Wander(m); break;
            case Deed.Assassinate: if (!DoAssassinate(m)) Wander(m); break;
            case Deed.Raid: if (!DoRaid(m)) Wander(m); break;
            case Deed.Drop: DoDrop(m); break;
            default:
                if (Sys.MeetingTonight(m, out var spot) && IsNight()) Walk(spot);
                else if (!Craft(m)) Wander(m);
                break;
        }
    }

    public override void FinishExecute(bool cancelled)
    {
        base.FinishExecute(cancelled);
        pathTraverser.Stop();
    }

    public override void OnEntityHurt(DamageSource source, float damage)
    {
        var who = source.GetCauseEntity();
        if (who != null && who != entity) { attacker = who; attackedAtMs = Now; }
        base.OnEntityHurt(source, damage);
    }

    bool IsNight()
    {
        double h = world.Calendar.HourOfDay;
        return h >= 20 || h < 4;
    }

    // ------------------------------------------------------------------ deeds

    bool DoHeal(Mage m)
    {
        // The hurt of any people, the Order's serfs included: the Lantern heals in secret, not by sides
        var hurt = world.GetEntitiesAround(entity.Pos.XYZ, (float)Sys.Config.DeedRange, 8, e => e != entity && e.Alive && IsPerson(e) && Health(e) is var (cur, max) && cur < max * 0.7f && !Sys.IsExile(e))
            .OrderBy(e => e.Pos.DistanceTo(entity.Pos)).FirstOrDefault();
        if (hurt == null) return false;
        if (Approach(hurt, 10)) return true;
        if (Cast("healother", hurt) || Cast("cure", hurt)) { Sys.Did(m, Deed.Heal); m.LastDeed = Deed.Live; }
        return true;
    }

    bool DoCurse(Mage m)
    {
        var victim = NearestOrder(Sys.Config.DeedRange);
        if (victim == null) return false;
        // A curse is cast unseen: only when no other Order eyes are close to the victim
        if (OrderNear(victim, 10) > 1) return false;
        if (Approach(victim, 14)) return true;
        if (Cast("weaken", victim) || Cast("wither", victim)) { Sys.Did(m, Deed.Curse); m.LastDeed = Deed.Live; }
        return true;
    }

    bool DoAssassinate(Mage m)
    {
        target = target != null && target.Alive ? target : NearestOrder(Sys.Config.DeedRange * 2, lone: true);
        if (target == null) return false;
        if (!TryStrike(m, target)) { target = null; return false; }
        return true;
    }

    bool DoRaid(Mage m)
    {
        target = target != null && target.Alive && target.Pos.DistanceTo(entity.Pos) < 40 ? target : NearestOrder(Sys.Config.DeedRange * 1.5);
        if (target == null) return false;
        TryStrike(m, target);
        return true;
    }

    void DoHunt(Mage m)
    {
        var quarry = Sys.QuarryOf(m);
        if (quarry is Entity e && e.Alive && e.Pos.DistanceTo(entity.Pos) < 48)
        {
            TryStrike(m, e);
            return;
        }
        var at = quarry is Entity q && q.Alive ? q.Pos.XYZ : Sys.LastSeenQuarry(m);
        if (at != null) Travel(m, at);
        else Wander(m);
    }

    void DoDrop(Mage m)
    {
        if (Sys.DropFor(m) is Vec3d drop)
        {
            if (entity.Pos.XYZ.HorizontalSquareDistanceTo(drop) < 4) { Sys.Did(m, Deed.Drop); m.LastDeed = Deed.Live; doing = Doing.Idle; }
            else Walk(drop);
        }
        else Wander(m);
    }

    /// <summary>Close in and cast attack spells; false if there is nothing to cast with.</summary>
    bool TryStrike(Mage m, Entity foe)
    {
        if (Approach(foe, 16)) return true;
        string[] order = m.Faction switch
        {
            Faction.Ember => new[] { "wither", "bonespear", "drainlife", "firebolt", "arcanemissile", "weaken" },
            Faction.Lantern => new[] { "entangle", "frostlance", "arcanemissile" },
            _ => new[] { "frostlance", "entangle", "arcanemissile" },
        };
        foreach (var code in order)
        {
            if (Cast(code, foe)) return true;
        }
        // Nothing castable right now: on cooldown is fine (wait), out of runes is not
        return RuneloreApi.IsOnCooldown(entity);
    }

    MageCraft craft;

    /// <summary>Daylight work when nothing else calls: make runes. True if that gave the mage something to do.</summary>
    bool Craft(Mage m)
    {
        if (!Sys.Config.CraftRunes || !Me.MayCraft || IsNight()) return false;
        var home = Sys.HomeOf(m);
        if (home == null || entity.Pos.XYZ.HorizontalDistanceTo(home) > 40) return false;
        craft ??= new MageCraft(Me);
        var go = craft.Plan(home);
        string state = $"{craft.Doing ?? "idle"}{(craft.LastProblem != null ? " / " + craft.LastProblem : "")}"
            + (go != null ? $" / walking to {go.X:0},{go.Y:0},{go.Z:0} from {entity.Pos.X:0},{entity.Pos.Y:0},{entity.Pos.Z:0}" : "");
        if (state != Me.CraftState && Sys.Config.Debug) world.Logger.Notification("[MagesGuild] {0} crafting: {1}", m.Name, state);
        Me.CraftState = state;
        if (go != null) { Walk(go); return true; }
        return craft.Doing != null;
    }

    // ------------------------------------------------------------------ travel: on foot, by teleport, by portal

    long portalOpenedMs;

    /// <summary>
    /// Go somewhere far. In sight of players a mage walks like anyone. Unseen, a long trip is made by magic: a lone
    /// mage teleports, a party opens a portal, waits for the others to step through, follows, and closes it behind.
    /// Every cast costs runes from the pouch; without them, or without the spell, the mage walks.
    /// </summary>
    void Travel(Mage m, Vec3d dest)
    {
        var here = entity.Pos.XYZ;
        double d = here.HorizontalDistanceTo(dest);
        if (d < 3) { if (RuneloreApi.HasOpenPortal(entity)) RuneloreApi.ClosePortal(entity); return; }

        // My own portal is open
        if (RuneloreApi.HasOpenPortal(entity))
        {
            var ends = RuneloreApi.OpenPortalEnds(entity);
            if (ends == null) return; // the far side is still opening
            var (near, far) = ends.Value;
            if (here.HorizontalDistanceTo(far) < 6) { RuneloreApi.ClosePortal(entity); Sys.Travelled(m, "portal"); return; }
            bool othersWaiting = Sys.Companions(Me, dest).Any(o => o.Pos.XYZ.HorizontalDistanceTo(near) < 12);
            if (othersWaiting && Now - portalOpenedMs < 20000) { Walk(near.AddCopy(2, 0, 0)); return; }
            Walk(near);
            return;
        }
        // A companion's portal leads where I am going
        if (Sys.FellowPortal(Me, dest) is Vec3d door) { Walk(door); return; }

        if (d > Sys.Config.TeleportDistance && !Sys.PlayerNear(here))
        {
            var party = Sys.Companions(Me, dest).Where(o => o.Pos.DistanceTo(entity.Pos) < 10).ToList();
            if (party.Count > 0 && RuneloreApi.Knows(entity, "portal") && Sys.FellowPortal(Me, dest) == null)
            {
                RuneloreApi.SetAnchor(entity, dest);
                if (Cast("portal", entity)) { portalOpenedMs = Now; return; }
            }
            if (RuneloreApi.Knows(entity, "teleport"))
            {
                RuneloreApi.SetAnchor(entity, dest);
                if (Cast("teleport", entity)) { Sys.Travelled(m, "teleport"); return; }
            }
        }
        Walk(dest, far: true);
    }

    // ------------------------------------------------------------------ casting and moving

    bool Cast(string code, Entity at)
    {
        if (Now < nextCastMs) return false;
        if (!RuneloreApi.Knows(entity, code)) return false;
        Face(at);
        if (!RuneloreApi.TryCast(entity, code, out string why))
        {
            if (Sys.Config.Debug) world.Logger.Debug("[MagesGuild] {0} cannot cast {1}: {2}", Me.GetName(), code, why);
            return false;
        }
        pathTraverser.Stop();
        entity.AnimManager.StartAnimation("hit");
        doing = Doing.Casting;
        nextCastMs = Now + 600;
        Sys.SyncPouch(Me);
        return true;
    }

    void Face(Entity at)
    {
        if (at == entity) { entity.Pos.Pitch = -GameMath.PIHALF * 0.9f; return; }
        double dx = at.Pos.X - entity.Pos.X, dz = at.Pos.Z - entity.Pos.Z;
        double dy = at.Pos.Y + at.LocalEyePos.Y * 0.6 - (entity.Pos.Y + entity.LocalEyePos.Y);
        double flat = Math.Sqrt(dx * dx + dz * dz);
        // AheadCopy walks (-sin yaw, sin pitch, -cos yaw), so the yaw that points at (dx, dz) is atan2(-dx, -dz)
        float yaw = (float)Math.Atan2(-dx, -dz);
        entity.Pos.Yaw = yaw;
        entity.BodyYaw = yaw;
        entity.Pos.Pitch = (float)Math.Atan2(dy, Math.Max(0.1, flat));
    }

    /// <summary>Walk until within range of the entity; true while still walking.</summary>
    bool Approach(Entity e, double range)
    {
        if (e.Pos.DistanceTo(entity.Pos) <= range) { if (doing == Doing.Walking) pathTraverser.Stop(); doing = Doing.Idle; return false; }
        Walk(e.Pos.XYZ);
        return true;
    }

    void Walk(Vec3d to, bool far = false)
    {
        if (to == null) return;
        // Long roads are walked in legs the path finder can manage
        var here = entity.Pos.XYZ;
        double d = here.DistanceTo(to);
        var leg = d > 32 ? here.AddCopy((to.X - here.X) / d * 24, 0, (to.Z - here.Z) / d * 24) : to.Clone();
        if (world.BlockAccessor.GetChunkAtBlockPos(leg.AsBlockPos) == null) return; // still loading ahead
        if (d > 32) leg.Y = world.BlockAccessor.GetTerrainMapheightAt(leg.AsBlockPos) + 1;
        if (doing == Doing.Walking && goal != null && goal.SquareDistanceTo(leg) < 9 && pathTraverser.Active) return;
        goal = leg;
        doing = Doing.Walking;
        pathTraverser.NavigateTo_Async(leg, far ? speed * 1.3f : speed, 1.5f, () => doing = Doing.Idle, () => doing = Doing.Idle, () => doing = Doing.Idle);
    }

    void Away(Vec3d from)
    {
        var here = entity.Pos.XYZ;
        var dir = here.SubCopy(from);
        dir.Y = 0;
        if (dir.Length() < 0.1) dir.Set(1, 0, 0);
        dir.Normalize();
        Walk(here.AddCopy(dir.X * 20, 0, dir.Z * 20));
    }

    void Wander(Mage m)
    {
        var home = Sys.HomeOf(m);
        if (home == null) return;
        if (entity.Pos.XYZ.HorizontalSquareDistanceTo(home) > 40 * 40) { Travel(m, home); return; }
        if (doing == Doing.Walking && pathTraverser.Active) return;
        // Ordinary life: keep near home, rest at night
        if (IsNight() && entity.Pos.XYZ.HorizontalSquareDistanceTo(home) < 64) return;
        if (world.Rand.NextDouble() > 0.15) return;
        double a = world.Rand.NextDouble() * Math.PI * 2, r = IsNight() ? 2 : 4 + world.Rand.NextDouble() * 14;
        var to = home.AddCopy(Math.Cos(a) * r, 0, Math.Sin(a) * r);
        to.Y = world.BlockAccessor.GetTerrainMapheightAt(to.AsBlockPos) + 1;
        Walk(to);
    }

    // ------------------------------------------------------------------ looking around

    static bool IsPerson(Entity e) => e is EntityPlayer || e is EntityDressedHumanoid;

    static (float cur, float max)? Health(Entity e)
    {
        var h = e.GetBehavior<EntityBehaviorHealth>();
        return h == null ? null : (h.Health, h.MaxHealth);
    }

    Entity NearestOrder(double range, bool lone = false) =>
        world.GetEntitiesAround(entity.Pos.XYZ, (float)range, 8, e => e.Alive && Sys.IsOrder(e) && (!lone || OrderNear(e, 12) <= 1))
            .OrderBy(e => e.Pos.DistanceTo(entity.Pos)).FirstOrDefault();

    int OrderNear(Entity e, double range) => world.GetEntitiesAround(e.Pos.XYZ, (float)range, 6, o => o.Alive && Sys.IsOrder(o)).Length;
}
