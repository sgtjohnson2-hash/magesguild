using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace MagesGuild.Mod;

/// <summary>
/// Vanilla controlled physics, except that a mage stays simulated with no player near. The server skips physics for
/// entities no player tracks (Entity.IsTracked == 0), which left unwatched NPCs hanging and every long walk failing;
/// this marks the mage low-res tracked first (the same fix the Holy Order's knights use).
/// </summary>
public class EntityBehaviorMagePhysics : EntityBehaviorControlledPhysics
{
    public EntityBehaviorMagePhysics(Entity entity) : base(entity) { }

    public override void OnGameTick(float deltaTime)
    {
        if (entity.World.Side == EnumAppSide.Server && entity.IsTracked == 0 && entity.AlwaysActive && entity.Alive) entity.IsTracked = 1;
        base.OnGameTick(deltaTime);
    }
}
