using System.Collections.Generic;
using System.Linq;

namespace MagesGuild.Core;

/// <summary>Where a mage stands. Alignment is a number, the faction is just where it falls.</summary>
public enum Faction { Lantern, Grey, Ember }

public enum Rank { Apprentice, Initiate, Adept, Magister, Councillor }

public enum MageStatus
{
    /// <summary>Living a cover life in a settlement, or at the holding.</summary>
    Hidden,
    /// <summary>Known for what they are. Must flee to the holding or a tolerant realm.</summary>
    Exposed,
    /// <summary>Taken by the Order.</summary>
    Captured,
    /// <summary>Cast out by the council. Hunted for life.</summary>
    Exiled,
    Dead
}

/// <summary>How far the council lets the Guild go against the Order, decided by vote.</summary>
public enum Stance
{
    /// <summary>Stay hidden. Help quietly, teach, wait.</summary>
    Hidden,
    /// <summary>Strike at the Order from the shadows: sabotage, curses, a death that looks like an accident.</summary>
    ShadowWar,
    /// <summary>Open war on the Order.</summary>
    OpenRevolt
}

/// <summary>What a mage does with a day.</summary>
public enum Deed
{
    Live,          // keep up the cover: work, trade, be seen at church
    Study,         // read, practise; slow growth in power
    StudyForbidden,// faster growth, leaves taint
    Heal,          // mend a sick or hurt neighbour in secret
    Ward,          // protect the settlement from blight and beasts
    Teach,         // look for a gifted child; train an apprentice
    Shelter,       // hide someone the Order is hunting
    Sabotage,      // spoil the Order's stores, tools, works
    Curse,         // sicken an Order man or his beasts
    Assassinate,   // kill an Order officer and make it look natural
    Raid,          // open attack on the Order
    Meet,          // cell meeting at the meeting spot
    Drop,          // leave or collect a message at a dead drop
    Flee,          // run for the holding
    Hunt           // pursue an exile
}

public sealed class Mage
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool Female { get; set; }
    public int Age { get; set; }
    /// <summary>-1 = utterly ruthless, +1 = saintly.</summary>
    public double Alignment { get; set; }
    /// <summary>0..1. Ambition pushes toward rank and toward bending rules.</summary>
    public double Ambition { get; set; }
    /// <summary>0..1. Caution keeps the cover intact and the mouth shut under questioning.</summary>
    public double Caution { get; set; }
    /// <summary>0..1. Loyalty to the council and its law.</summary>
    public double Loyalty { get; set; }
    /// <summary>0..1. Grows with study and years.</summary>
    public double Power { get; set; }
    public Rank Rank { get; set; }
    public MageStatus Status { get; set; }
    /// <summary>Cell this mage belongs to, or null for council members and the holding's staff.</summary>
    public int? CellId { get; set; }
    public int? SettlementId { get; set; }
    /// <summary>What the neighbours think this person is.</summary>
    public string Cover { get; set; } = "";
    /// <summary>0..1, how strongly the neighbours (and the Order) suspect witchcraft.</summary>
    public double Suspicion { get; set; }
    /// <summary>Grows each time the mage acts against the council's stance or law.</summary>
    public double Defiance { get; set; }
    /// <summary>Taint from forbidden study and spells (Runelore). The mod keeps it in step with the entity.</summary>
    public double Taint { get; set; }
    public long? MentorId { get; set; }
    public int JoinedDay { get; set; }
    public int WarnedDay { get; set; } = -1000;
    public int ExposedDay { get; set; } = -1;
    public int? ExposedIn { get; set; }
    public Deed LastDeed { get; set; }
    /// <summary>The game entity, once the mod has spawned one.</summary>
    public long? EntityId { get; set; }
    /// <summary>Runes and reagents the mage carries (item code -> count). The mod keeps it in step with the NPC's pouch.</summary>
    public Dictionary<string, int> Pouch { get; set; } = new();
    /// <summary>Where the mage's body was last seen by the mod (null while the mage has never had one).</summary>
    public V3? LastPos { get; set; }

    public Faction Faction => Alignment >= 0.2 ? Faction.Lantern : Alignment <= -0.2 ? Faction.Ember : Faction.Grey;
    public bool Active => Status is MageStatus.Hidden or MageStatus.Exposed;
    public override string ToString() => $"{Name} ({Rank}, {Faction}, {Status})";
}

public sealed class Passphrase
{
    public string Challenge { get; set; } = "";
    public string Response { get; set; } = "";
    /// <summary>The sign that goes with it, described for roleplay.</summary>
    public string Sign { get; set; } = "";
}

public sealed class DeadDrop
{
    public V3 Pos { get; set; }
    /// <summary>What the place looks like, so a player in the know can find it.</summary>
    public string Hint { get; set; } = "";
    public List<string> Messages { get; set; } = new();
}

public sealed class Cell
{
    public int Id { get; set; }
    public int SettlementId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Centre of the settlement the cell hides in; secrets are placed around it.</summary>
    public V3 Home { get; set; }
    public List<long> Members { get; set; } = new();
    public V3 MeetingSpot { get; set; }
    public string MeetingHint { get; set; } = "";
    public Passphrase Phrase { get; set; } = new();
    public List<DeadDrop> Drops { get; set; } = new();
    public int LastMeetingDay { get; set; } = -1;
    /// <summary>The Order knows of this cell. Its meeting spot and phrase must change, its members scatter.</summary>
    public bool Compromised { get; set; }
}

/// <summary>A place where people live. Supplied by the world: Order lands, rebel kingdoms, communes, plain villages.</summary>
public sealed class Settlement
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public V3 Center { get; set; }
    /// <summary>Who rules it, e.g. "order", "kingdom:3", "commune:1", "none".</summary>
    public string Ruler { get; set; } = "none";
    /// <summary>The realm welcomes strangers (Holy Order's Polity.WelcomesStrangers).</summary>
    public bool Tolerant { get; set; }
    /// <summary>0..1, how hard the Order looks for witchcraft here.</summary>
    public double Inquisition { get; set; }
    /// <summary>How many children could be gifted. Apprentices are found among them.</summary>
    public int Children { get; set; }
}

public sealed class Hunt
{
    public int Id { get; set; }
    public long TargetId { get; set; }
    public List<long> Hunters { get; set; } = new();
    public int StartedDay { get; set; }
    public V3? LastKnown { get; set; }
    public bool Closed { get; set; }
    public string Reason { get; set; } = "";
}

/// <summary>Something that happened, for logs, chat rumours and other mods.</summary>
public sealed record GuildEvent(int Day, string Kind, string Text, long? MageId = null, int? SettlementId = null);

/// <summary>The whole Guild, as saved with the world.</summary>
public sealed class GuildState
{
    public int Day { get; set; }
    public int Seed { get; set; }
    public long NextMageId { get; set; } = 1;
    public int NextCellId { get; set; } = 1;
    public int NextHuntId { get; set; } = 1;
    public bool Founded { get; set; }
    public V3 Holding { get; set; }
    public string HoldingName { get; set; } = "";
    public int Seats { get; set; } = 7;
    public List<long> Council { get; set; } = new();
    public long? ArchmageId { get; set; }
    public Stance Stance { get; set; } = Stance.Hidden;
    public int StanceSince { get; set; }
    public List<Mage> Mages { get; set; } = new();
    public List<Cell> Cells { get; set; } = new();
    public List<Hunt> Hunts { get; set; } = new();
    /// <summary>Goodwill earned with each tolerant ruler by good deeds there, keyed by Settlement.Ruler.</summary>
    public Dictionary<string, double> Standing { get; set; } = new();
    /// <summary>Rulers who have taken a mage onto their council: ruler → mage id.</summary>
    public Dictionary<string, long> Advisors { get; set; } = new();
    /// <summary>Order pressure felt by the Guild: rises with captures and burnings, fades with time.</summary>
    public double Pressure { get; set; }
    public List<GuildEvent> Log { get; set; } = new();
    /// <summary>Players a cell has taken as friends after the pass-phrase (player uid -> cell ids).</summary>
    public Dictionary<string, List<int>> Friends { get; set; } = new();
    /// <summary>Whether the founding pouches were handed out (once, ever).</summary>
    public bool KitsGiven { get; set; }
    /// <summary>Stable settlement ids for places other mods report (key -> id), and settlements an admin added.</summary>
    public Dictionary<string, int> SettlementKeys { get; set; } = new();
    public List<Settlement> ExtraSettlements { get; set; } = new();

    public Mage? Get(long id) => Mages.FirstOrDefault(m => m.Id == id);
    public Cell? CellOf(Mage m) => m.CellId is int c ? Cells.FirstOrDefault(x => x.Id == c) : null;
    public IEnumerable<Mage> Living => Mages.Where(m => m.Status != MageStatus.Dead);
    public IEnumerable<Mage> Councillors => Council.Select(Get).Where(m => m != null && m.Status != MageStatus.Dead)!;
}
