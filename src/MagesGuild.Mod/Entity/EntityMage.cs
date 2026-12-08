using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace MagesGuild.Mod;

/// <summary>
/// A mage's body: a villager to look at (vanilla dressed humanoid), with a rune pouch the Runelore casting code reads
/// through <c>RuneloreApi.ReagentSources</c>. Who the mage is (name, cell, deeds, pouch) lives in the Guild record;
/// the body only carries the record's id in "magesguildId".
/// </summary>
public class EntityMage : EntityDressedHumanoid
{
    public const string IdKey = "magesguildId";
    public const string ExposedKey = "magesguildExposed";
    public const string FactionKey = "magesguildFaction";

    InventoryGeneric pouch;

    /// <summary>What the mage's hands are busy with (rune crafting), and the last thing that stopped it. For admins and tests.</summary>
    public string CraftState { get; set; } = "";
    /// <summary>Set false to keep this mage from rune crafting (admin or tests).</summary>
    public bool MayCraft { get; set; } = true;

    public long MageId
    {
        get => WatchedAttributes.GetLong(IdKey, -1);
        set => WatchedAttributes.SetLong(IdKey, value);
    }

    /// <summary>Mages live in the world like anyone else; they never despawn while alive.</summary>
    public override bool ShouldDespawn => !Alive && base.ShouldDespawn;

    /// <summary>Like the Order's knights, mages keep living (and walking) when no player is near.</summary>
    public override bool AlwaysActive => true;

    public InventoryGeneric Pouch
    {
        get
        {
            if (pouch == null && Api != null)
            {
                pouch = new InventoryGeneric(24, "magesguild-pouch-" + EntityId, Api);
            }
            return pouch;
        }
    }

    /// <summary>Fill the pouch from the record's counts (on spawn or load). Unknown codes are skipped and logged.</summary>
    public void LoadPouch(Dictionary<string, int> counts)
    {
        var inv = Pouch;
        if (inv == null) return;
        foreach (var slot in inv) slot.Itemstack = null;
        int i = 0;
        foreach (var (code, count) in counts.Where(kv => kv.Value > 0))
        {
            var item = World.GetItem(new AssetLocation(code));
            if (item == null) { Api.Logger.Warning("[MagesGuild] Unknown pouch item {0}", code); continue; }
            int left = count;
            while (left > 0 && i < inv.Count)
            {
                int n = System.Math.Min(left, item.MaxStackSize);
                inv[i++].Itemstack = new ItemStack(item, n);
                left -= n;
            }
        }
    }

    public int Count(System.Func<ItemStack, bool> match) => Pouch == null ? 0 : Pouch.Where(s => s.Itemstack != null && match(s.Itemstack)).Sum(s => s.StackSize);
    public int Count(string codeWildcard) => Count(st => WildcardUtil.Match(new AssetLocation(codeWildcard), st.Collectible.Code));
    public ItemSlot FirstSlot(System.Func<ItemStack, bool> match) => Pouch?.FirstOrDefault(s => s.Itemstack != null && match(s.Itemstack));

    /// <summary>Take up to n matching items out of the pouch (from as many stacks as needed).</summary>
    public int Remove(System.Func<ItemStack, bool> match, int n)
    {
        int left = n;
        foreach (var s in Pouch)
        {
            if (left <= 0) break;
            if (s.Itemstack == null || !match(s.Itemstack)) continue;
            int t = System.Math.Min(left, s.StackSize);
            s.TakeOut(t);
            s.MarkDirty();
            left -= t;
        }
        return n - left;
    }

    /// <summary>Put a stack in the pouch; returns what didn't fit.</summary>
    public ItemStack Put(ItemStack stack)
    {
        if (stack == null || Pouch == null) return stack;
        var src = new DummySlot(stack.Clone());
        foreach (var s in Pouch.Where(s => s.Itemstack != null && s.Itemstack.Equals(World, src.Itemstack, Vintagestory.API.Config.GlobalConstants.IgnoredStackAttributes)))
        {
            if (src.Empty) break;
            src.TryPutInto(World, s, src.StackSize);
        }
        foreach (var s in Pouch.Where(s => s.Itemstack == null))
        {
            if (src.Empty) break;
            src.TryPutInto(World, s, src.StackSize);
        }
        return src.Empty ? null : src.Itemstack;
    }

    /// <summary>What the pouch holds now (after casting spent some of it).</summary>
    public Dictionary<string, int> CountPouch()
    {
        var d = new Dictionary<string, int>();
        if (pouch == null) return d;
        foreach (var slot in pouch)
        {
            if (slot.Itemstack == null) continue;
            string code = slot.Itemstack.Collectible.Code.ToString();
            d[code] = d.GetValueOrDefault(code) + slot.Itemstack.StackSize;
        }
        return d;
    }

    public override void OnInteract(EntityAgent byEntity, ItemSlot itemslot, Vintagestory.API.MathTools.Vec3d hitPosition, EnumInteractMode mode)
    {
        if (mode == EnumInteractMode.Interact && World.Side == EnumAppSide.Server && byEntity is EntityPlayer plr && itemslot?.Itemstack != null
            && MagesGuildSystem.Instance?.TakeGift(this, plr, itemslot) == true) return;
        base.OnInteract(byEntity, itemslot, hitPosition, mode);
    }
}
