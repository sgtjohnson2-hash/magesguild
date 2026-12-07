using System;
using System.Collections.Generic;
using System.Linq;

namespace MagesGuild.Core;

public sealed class GuildConfig
{
    /// <summary>Every mage alive at the start: the council, the holding's staff, and the rest spread in cells.</summary>
    public int FoundingMages { get; set; } = 20;
    public int Seats { get; set; } = 7;
    public int HoldingStaff { get; set; } = 3;
    public int MaxCells { get; set; } = 12;
    public int MinCellSize { get; set; } = 2;
    public int MaxCellSize { get; set; } = 6;
    public int DaysPerYear { get; set; } = 108;
    public int MeetingEveryDays { get; set; } = 5;
    public int StanceVoteEveryDays { get; set; } = 27;
    /// <summary>How much the council weighs keeping good and evil balanced against merit when filling a seat.</summary>
    public double BalanceWeight { get; set; } = 1.2;
    public double WarnDefiance { get; set; } = 2;
    public double ExileDefiance { get; set; } = 5;
    /// <summary>Suspicion at which the neighbours (and the Order) know what a mage is.</summary>
    public double ExposeAt { get; set; } = 0.8;
    /// <summary>Goodwill a tolerant ruler needs before a mage is welcome on their council.</summary>
    public double AdvisorStanding { get; set; } = 1.5;
    public double PressureDecayPerDay { get; set; } = 0.01;
}

/// <summary>
/// The Guild's brain. Call <see cref="Tick"/> once per game day with the settlements the world knows about.
/// It decides what every mage does, how the council votes, who is exposed, who is exiled and who hunts them.
/// The mod turns those decisions into walking, talking and spellcasting NPCs, and reports back what happened
/// in the world (deaths, captures, sightings) through the Report methods. Nothing here creates items.
/// </summary>
public sealed class Guild
{
    public GuildState S { get; }
    public GuildConfig Cfg { get; }
    readonly Rng rng;

    public event Action<GuildEvent>? OnEvent;

    public Guild(GuildState state, GuildConfig cfg)
    {
        S = state;
        Cfg = cfg;
        if (S.Seed == 0) S.Seed = Environment.TickCount | 1;
        rng = new Rng(S.Seed + S.Day * 7919);
    }

    void Emit(string kind, string text, Mage? m = null, int? settlement = null)
    {
        var e = new GuildEvent(S.Day, kind, text, m?.Id, settlement ?? m?.SettlementId);
        S.Log.Add(e);
        if (S.Log.Count > 400) S.Log.RemoveRange(0, S.Log.Count - 400);
        OnEvent?.Invoke(e);
    }

    // ------------------------------------------------------------------ founding

    public void Found(V3 holding, IReadOnlyList<Settlement> settlements)
    {
        if (S.Founded) return;
        S.Founded = true;
        S.Holding = holding;
        S.HoldingName = rng.Pick(Lore.HoldingNames);
        S.Seats = Cfg.Seats;

        // The founding council is balanced on purpose: alternate light and dark around a grey middle
        for (int i = 0; i < Cfg.Seats; i++)
        {
            double side = i == 0 ? 0 : (i % 2 == 1 ? 1 : -1);
            var m = NewMage(Rank.Councillor, age: rng.Next(45, 80), alignment: Mathx.Clamp(side * rng.Range(0.35, 0.9) + rng.Range(-0.1, 0.1), -1, 1));
            m.Power = rng.Range(0.7, 0.95);
            m.Loyalty = rng.Range(0.6, 0.95);
            S.Council.Add(m.Id);
        }
        S.ArchmageId = S.Councillors.OrderByDescending(m => m.Power).First().Id;
        int left = Math.Max(0, Cfg.FoundingMages - Cfg.Seats);
        // Cells take everyone the holding doesn't keep, spread as evenly as the settlements allow
        var homes = settlements.Take(Cfg.MaxCells).ToList();
        int inCells = homes.Count == 0 ? 0 : Math.Max(0, left - Cfg.HoldingStaff);
        int cells = Math.Min(homes.Count, Math.Max(inCells > 0 ? 1 : 0, inCells / Math.Max(1, Cfg.MinCellSize)));
        int staff = left - inCells;
        int sign = 1;
        // Outside the council, light and dark are also founded in balance, with greys between
        double Balanced() { sign = -sign; return Mathx.Clamp(sign * Math.Abs(RandomAlignment()) + rng.Range(-0.1, 0.1), -1, 1); }
        for (int i = 0; i < staff; i++)
        {
            var m = NewMage(Rank.Adept, age: rng.Next(25, 60), alignment: Balanced());
            m.Power = rng.Range(0.45, 0.7);
        }
        for (int c = 0; c < cells; c++)
        {
            int size = inCells / cells + (c < inCells % cells ? 1 : 0);
            FoundCell(homes[c], size, Balanced);
        }
        Emit("founded", $"The Guild gathers at {S.HoldingName}: {S.Mages.Count} mages, a council of {Cfg.Seats}, {S.Cells.Count} cells in hiding.");
    }

    double RandomAlignment() => Mathx.Clamp(Gaussian() * 0.5, -1, 1);

    double Gaussian()
    {
        double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Sin(2 * Math.PI * u2);
    }

    Mage NewMage(Rank rank, int age, double alignment)
    {
        bool female = rng.Chance(0.5);
        var m = new Mage
        {
            Id = S.NextMageId++,
            Female = female,
            Name = $"{rng.Pick(female ? Lore.FemaleNames : Lore.MaleNames)} {rng.Pick(Lore.Surnames)}",
            Age = age,
            Alignment = alignment,
            Ambition = rng.NextDouble(),
            Caution = rng.NextDouble(),
            Loyalty = rng.Range(0.4, 0.9),
            Power = rank switch { Rank.Apprentice => 0.05, Rank.Initiate => 0.25, Rank.Adept => 0.45, Rank.Magister => 0.7, _ => 0.8 },
            Rank = rank,
            Status = MageStatus.Hidden,
            Cover = rng.Pick(Lore.Covers),
            JoinedDay = S.Day
        };
        S.Mages.Add(m);
        return m;
    }

    Cell FoundCell(Settlement st, int size, Func<double>? alignment = null)
    {
        var used = S.Cells.Select(c => c.Name).ToHashSet();
        var free = Lore.CellNames.Where(n => !used.Contains(n)).ToArray();
        var cell = new Cell
        {
            Id = S.NextCellId++,
            SettlementId = st.Id,
            Name = free.Length > 0 ? rng.Pick(free) : $"Cell {S.NextCellId}",
        };
        NewSecrets(cell, st);
        S.Cells.Add(cell);
        for (int i = 0; i < size; i++)
        {
            var rank = i == 0 ? Rank.Magister : rng.Chance(0.5) ? Rank.Adept : Rank.Initiate;
            var m = NewMage(rank, rng.Next(18, 70), alignment?.Invoke() ?? RandomAlignment());
            Join(m, cell);
        }
        return cell;
    }

    void Join(Mage m, Cell cell)
    {
        if (S.CellOf(m) is Cell old) old.Members.Remove(m.Id);
        m.CellId = cell.Id;
        m.SettlementId = cell.SettlementId;
        if (!cell.Members.Contains(m.Id)) cell.Members.Add(m.Id);
    }

    void Leave(Mage m)
    {
        if (S.CellOf(m) is Cell c) c.Members.Remove(m.Id);
        m.CellId = null;
    }

    /// <summary>New meeting spot, pass-phrase, sign and dead drops. Done at founding and whenever the cell may be known.</summary>
    void NewSecrets(Cell cell, Settlement st) => NewSecrets(cell, st.Center);

    void NewSecrets(Cell cell, V3 center)
    {
        cell.Home = center;
        var st = new Settlement { Center = center };
        double a = rng.NextDouble() * Math.PI * 2, r = rng.Range(25, 60);
        cell.MeetingSpot = new V3(st.Center.X + Math.Cos(a) * r, st.Center.Y, st.Center.Z + Math.Sin(a) * r);
        cell.MeetingHint = rng.Pick(Lore.MeetingHints);
        var (c, resp) = rng.Pick(Lore.Phrases);
        cell.Phrase = new Passphrase { Challenge = c, Response = resp, Sign = rng.Pick(Lore.Signs) };
        cell.Drops.Clear();
        int drops = rng.Next(1, 3);
        for (int i = 0; i < drops; i++)
        {
            double b = rng.NextDouble() * Math.PI * 2, d = rng.Range(10, 40);
            cell.Drops.Add(new DeadDrop { Pos = new V3(st.Center.X + Math.Cos(b) * d, st.Center.Y, st.Center.Z + Math.Sin(b) * d), Hint = rng.Pick(Lore.DropHints) });
        }
        cell.Compromised = false;
    }

    // ------------------------------------------------------------------ the day

    public void Tick(IReadOnlyList<Settlement> settlements)
    {
        S.Day++;
        rng.Reseed(S.Seed + S.Day * 7919);
        var bySettlement = settlements.ToDictionary(s => s.Id);
        S.Pressure = Math.Max(0, S.Pressure - Cfg.PressureDecayPerDay);

        RehomeOrphanedCells(bySettlement);
        foreach (var m in S.Mages.Where(m => m.Status != MageStatus.Dead && m.Status != MageStatus.Captured).ToList())
        {
            Settlement? st = m.SettlementId is int sid && bySettlement.TryGetValue(sid, out var s) ? s : null;
            Live(m, st);
        }
        Meetings(bySettlement);
        Council(bySettlement);
        Hunts();
        Spread(settlements);
        Advisors(bySettlement);
    }

    void RehomeOrphanedCells(Dictionary<int, Settlement> known)
    {
        foreach (var cell in S.Cells.Where(c => !known.ContainsKey(c.SettlementId)).ToList())
        {
            // The settlement is gone (abandoned, destroyed, out of the world's knowledge): its people go to the holding
            foreach (var id in cell.Members.ToList()) if (S.Get(id) is Mage m) { Leave(m); m.SettlementId = null; }
            S.Cells.Remove(cell);
            Emit("cell-dissolved", $"{cell.Name} has no home any more; its members withdraw to {S.HoldingName}.");
        }
    }

    void Live(Mage m, Settlement? st)
    {
        if (S.Day % Cfg.DaysPerYear == 0) Age(m);
        if (m.Status == MageStatus.Dead) return;

        if (m.Status == MageStatus.Exposed && m.SettlementId == null && S.Day - m.ExposedDay >= 90) NewLife(m);

        var deed = ChooseDeed(m, st);
        m.LastDeed = deed;
        Do(m, st, deed);
        Promote(m);
    }

    /// <summary>After a season at the holding, an exposed mage is sent to another town under a new name.</summary>
    void NewLife(Mage m)
    {
        var cell = S.Cells.Where(c => c.SettlementId != m.ExposedIn && c.Members.Count < Cfg.MaxCellSize)
            .OrderBy(c => c.Members.Count).FirstOrDefault();
        if (cell == null) return;
        string old = m.Name;
        m.Name = $"{rng.Pick(m.Female ? Lore.FemaleNames : Lore.MaleNames)} {rng.Pick(Lore.Surnames)}";
        m.Cover = rng.Pick(Lore.Covers);
        m.Suspicion = 0;
        m.Status = MageStatus.Hidden;
        Join(m, cell);
        Emit("new-life", $"{old} is gone; a {m.Cover} called {m.Name} settles quietly elsewhere.", m, cell.SettlementId);
    }

    void Age(Mage m)
    {
        m.Age++;
        if (m.Age > 70 && rng.Chance((m.Age - 70) * 0.03))
        {
            Die(m, "old age");
        }
    }

    void Promote(Mage m)
    {
        if (m.Rank == Rank.Councillor) return;
        var next = m.Rank switch
        {
            Rank.Apprentice when m.Power >= 0.25 && S.Day - m.JoinedDay >= Cfg.DaysPerYear => Rank.Initiate,
            Rank.Initiate when m.Power >= 0.45 => Rank.Adept,
            Rank.Adept when m.Power >= 0.7 => Rank.Magister,
            _ => m.Rank
        };
        if (next != m.Rank)
        {
            m.Rank = next;
            Emit("promoted", $"{m.Name} is raised to {next}.", m);
        }
    }

    bool OrderRules(Settlement? st) => st != null && st.Ruler == "order";

    public Deed ChooseDeed(Mage m, Settlement? st)
    {
        if (S.Hunts.Any(h => !h.Closed && h.Hunters.Contains(m.Id))) return Deed.Hunt;
        if (m.Status == MageStatus.Exposed && m.SettlementId != null) return Deed.Flee;

        double good = Math.Max(0, m.Alignment), evil = Math.Max(0, -m.Alignment);
        double order = st == null ? 0.2 : OrderRules(st) ? 1 : st.Tolerant ? 0.1 : 0.5;
        bool war = S.Stance >= Stance.ShadowWar, revolt = S.Stance == Stance.OpenRevolt;
        bool exiled = m.Status == MageStatus.Exiled;
        // An exile owes the council nothing; a loyal mage keeps to its stance
        double bend = exiled ? 1 : m.Ambition * (1 - m.Loyalty);

        var w = new Dictionary<Deed, double>
        {
            [Deed.Live] = 3 + m.Caution * 2 + m.Suspicion * 6,
            [Deed.Study] = 1.5 + m.Ambition,
            [Deed.StudyForbidden] = evil * 1.5 + m.Ambition * 0.5 + (m.Faction == Faction.Grey ? 0.2 : 0),
            [Deed.Heal] = st == null ? 0 : good * 2,
            [Deed.Ward] = st == null ? 0 : good,
            [Deed.Teach] = st == null || st.Children <= 0 || m.Rank < Rank.Adept || exiled ? 0 : 0.6 + good,
            [Deed.Shelter] = st == null ? 0 : good * 0.5,
            [Deed.Sabotage] = evil * order * (war ? 2 : 0.8 * bend),
            [Deed.Curse] = evil * order * (war ? 1.5 : 0.5 * bend),
            [Deed.Assassinate] = Math.Max(0, evil - 0.4) * order * (war ? 0.8 : 0.3 * bend),
            [Deed.Raid] = Math.Max(0, evil - 0.5) * order * (revolt ? 2 : 0.4 * bend),
            [Deed.Drop] = m.CellId != null ? 0.4 : 0,
        };
        if (m.Status == MageStatus.Exposed || m.SettlementId == null) { w[Deed.Heal] = w[Deed.Ward] = w[Deed.Teach] = w[Deed.Shelter] = 0; }

        double total = w.Values.Sum();
        double pick = rng.NextDouble() * total;
        foreach (var (deed, weight) in w)
        {
            pick -= weight;
            if (pick <= 0) return deed;
        }
        return Deed.Live;
    }

    /// <summary>How badly a deed breaks the council's law under the current stance. 0 = allowed.</summary>
    public double Severity(Deed d) => S.Stance switch
    {
        Stance.Hidden => d switch { Deed.Sabotage => 1, Deed.Curse => 1, Deed.Assassinate => 3, Deed.Raid => 5, _ => 0 },
        Stance.ShadowWar => d switch { Deed.Raid => 3, _ => 0 },
        _ => 0
    };

    static double Risk(Deed d) => d switch
    {
        Deed.Live => 0, Deed.Study => 0.002, Deed.StudyForbidden => 0.01, Deed.Heal => 0.03, Deed.Ward => 0.02,
        Deed.Teach => 0.03, Deed.Shelter => 0.05, Deed.Sabotage => 0.06, Deed.Curse => 0.05, Deed.Assassinate => 0.1,
        Deed.Raid => 1, Deed.Meet => 0.01, Deed.Drop => 0.005, _ => 0
    };

    void Do(Mage m, Settlement? st, Deed deed)
    {
        // Exposure: the Order's eyes, and the neighbours' tongues. Tolerant realms barely care
        double eyes = st == null ? 0 : st.Inquisition * (st.Tolerant ? 0.3 : 1) * (1 + S.Pressure);
        m.Suspicion = Mathx.Clamp01(m.Suspicion + Risk(deed) * (1.5 - m.Caution) * eyes * 4);
        if (deed == Deed.Live) m.Suspicion = Math.Max(0, m.Suspicion - 0.004);

        switch (deed)
        {
            case Deed.Study: m.Power = Math.Min(1, m.Power + 0.004 * (1 - m.Power) * (1 + m.Ambition)); break;
            case Deed.StudyForbidden:
                m.Power = Math.Min(1, m.Power + 0.01 * (1 - m.Power));
                m.Taint = Math.Min(100, m.Taint + 3);
                break;
            case Deed.Heal:
            case Deed.Ward:
            case Deed.Shelter:
                if (st != null && st.Tolerant) S.Standing[st.Ruler] = S.Standing.GetValueOrDefault(st.Ruler) + 0.02 + 0.03 * m.Power;
                break;
            case Deed.Teach: TryTakeApprentice(m, st!); break;
            case Deed.Sabotage:
            case Deed.Curse:
            case Deed.Assassinate:
            case Deed.Raid:
                S.Pressure = Math.Min(1, S.Pressure + Risk(deed) * 0.2 + 0.01);
                if (st != null && st.Tolerant) S.Standing[st.Ruler] = S.Standing.GetValueOrDefault(st.Ruler) - 0.1;
                Emit("deed-" + deed.ToString().ToLowerInvariant(), $"{m.Name} works {deed.ToString().ToLowerInvariant()} against the Order in {st?.Name ?? "the wilds"}.", m, st?.Id);
                break;
            case Deed.Flee:
                Leave(m);
                m.SettlementId = null;
                Emit("fled", $"{m.Name} slips away to {S.HoldingName}.", m);
                break;
        }

        if (m.Status != MageStatus.Exiled)
        {
            double sev = Severity(deed);
            if (sev > 0) m.Defiance += sev;
        }

        if (m.Status == MageStatus.Hidden && (m.Suspicion >= Cfg.ExposeAt || deed == Deed.Raid) && st != null)
        {
            Expose(m, st, byOwnHand: true);
        }
    }

    void Expose(Mage m, Settlement st, bool byOwnHand)
    {
        m.Status = MageStatus.Exposed;
        m.ExposedDay = S.Day;
        m.ExposedIn = st.Id;
        S.Pressure = Math.Min(1, S.Pressure + 0.05);
        Emit("exposed", $"{m.Name}, the {m.Cover} of {st.Name}, is named a witch.", m, st.Id);
        // Reckless exposure endangers everyone: the council counts it against the mage
        if (byOwnHand) m.Defiance += 1;
        // The cell may be traced through them
        if (S.CellOf(m) is Cell cell && rng.Chance(0.4 * (1 - m.Caution) + 0.1))
        {
            Compromise(cell, st);
        }
    }

    void Compromise(Cell cell, Settlement? st)
    {
        cell.Compromised = true;
        Emit("cell-compromised", $"The Order has wind of {cell.Name}. Its meeting place and words are changed.", null, cell.SettlementId);
        NewSecrets(cell, st?.Center ?? cell.Home);
    }

    void TryTakeApprentice(Mage mentor, Settlement st)
    {
        var cell = S.CellOf(mentor);
        if (cell == null) return;
        double chance = 0.025 * st.Children / (st.Children + 5.0);
        if (!rng.Chance(chance)) return;
        var a = NewMage(Rank.Apprentice, rng.Next(11, 16), Mathx.Clamp(mentor.Alignment * 0.5 + Gaussian() * 0.4, -1, 1));
        a.MentorId = mentor.Id;
        a.Loyalty = rng.Range(0.5, 0.95);
        a.Cover = "apprentice " + mentor.Cover;
        Join(a, cell);
        Emit("apprentice", $"{mentor.Name} has found a gifted child in {st.Name}: {a.Name}.", a, st.Id);
    }

    // ------------------------------------------------------------------ cells

    void Meetings(Dictionary<int, Settlement> known)
    {
        foreach (var cell in S.Cells)
        {
            if (S.Day - cell.LastMeetingDay < Cfg.MeetingEveryDays) continue;
            cell.LastMeetingDay = S.Day;
            var present = cell.Members.Select(S.Get).Where(m => m != null && m.Status == MageStatus.Hidden).ToList();
            if (present.Count == 0) continue;
            foreach (var m in present) m!.LastDeed = Deed.Meet;
            // At the meeting they compare notes: suspicion that one of them drew is shared out and lowered by care
            double avg = present.Average(m => m!.Suspicion);
            foreach (var m in present) m!.Suspicion = Math.Max(0, m.Suspicion * 0.95 + avg * 0.03);
            if (cell.Drops.Count > 0)
            {
                var drop = rng.Pick(cell.Drops);
                drop.Messages.Add($"Day {S.Day}: {present.Count} met. Stance is {S.Stance}.");
                if (drop.Messages.Count > 6) drop.Messages.RemoveAt(0);
            }
        }
    }

    void Spread(IReadOnlyList<Settlement> settlements)
    {
        // A crowded cell sends members to found a new one where there is none
        foreach (var cell in S.Cells.ToList())
        {
            if (cell.Members.Count <= Cfg.MaxCellSize || S.Cells.Count >= Cfg.MaxCells) continue;
            var empty = settlements.Where(st => S.Cells.All(c => c.SettlementId != st.Id)).ToList();
            if (empty.Count == 0) continue;
            var home = settlements.FirstOrDefault(s => s.Id == cell.SettlementId);
            var target = home == null ? empty[0] : empty.OrderBy(s => s.Center.HorizontalDistanceTo(home.Center)).First();
            var movers = cell.Members.Select(S.Get).Where(m => m != null && m.Status == MageStatus.Hidden && m.Rank >= Rank.Initiate)
                .OrderByDescending(m => m!.Power).Take(2).ToList();
            if (movers.Count < 2) continue;
            var fresh = new Cell { Id = S.NextCellId++, SettlementId = target.Id, Name = $"{cell.Name} Reborn" };
            var used = S.Cells.Select(c => c.Name).ToHashSet();
            var free = Lore.CellNames.Where(n => !used.Contains(n)).ToArray();
            if (free.Length > 0) fresh.Name = rng.Pick(free);
            NewSecrets(fresh, target);
            S.Cells.Add(fresh);
            foreach (var m in movers) Join(m!, fresh);
            Emit("cell-founded", $"{fresh.Name} takes root in {target.Name}.", movers[0], target.Id);
        }
    }

    // ------------------------------------------------------------------ council

    void Council(Dictionary<int, Settlement> known)
    {
        // Fill empty seats, one a day, keeping the balance
        S.Council.RemoveAll(id => S.Get(id) is not Mage c || c.Status is MageStatus.Dead or MageStatus.Captured or MageStatus.Exiled);
        if (S.Council.Count < S.Seats) Elect();
        if (S.ArchmageId is long a && !S.Council.Contains(a)) S.ArchmageId = null;
        if (S.ArchmageId == null && S.Council.Count > 0) S.ArchmageId = S.Councillors.OrderByDescending(m => m.Power + m.Age / 200.0).First().Id;

        if (S.Day - S.StanceSince >= Cfg.StanceVoteEveryDays) VoteStance();
        Judge();
    }

    /// <summary>Mean alignment of the sitting council. Zero is perfect balance.</summary>
    public double Balance => S.Councillors.Any() ? S.Councillors.Average(m => m.Alignment) : 0;

    public Mage? Elect()
    {
        var sitting = S.Councillors.ToList();
        var pool = S.Mages.Where(m => m.Status == MageStatus.Hidden && m.Rank == Rank.Magister).ToList();
        if (pool.Count == 0) pool = S.Mages.Where(m => m.Status == MageStatus.Hidden && m.Rank == Rank.Adept).ToList();
        if (pool.Count == 0) return null;
        double sum = sitting.Sum(m => m.Alignment);
        int n = sitting.Count + 1;
        Mage best = pool.OrderByDescending(c =>
        {
            double merit = c.Power * 0.6 + c.Loyalty * 0.3 + Math.Min(1, (S.Day - c.JoinedDay + c.Age * 10) / 1000.0) * 0.1;
            double newMean = (sum + c.Alignment) / n;
            return merit - Cfg.BalanceWeight * Math.Abs(newMean);
        }).First();
        Leave(best);
        best.SettlementId = null;
        best.Rank = Rank.Councillor;
        S.Council.Add(best.Id);
        Emit("elected", $"{best.Name} takes a seat on the council ({best.Faction}). The council's balance is now {Balance:+0.00;-0.00}.", best);
        return best;
    }

    /// <summary>Where a councillor wants the Guild to stand.</summary>
    public Stance Preference(Mage c)
    {
        double p = -c.Alignment * 0.8 + S.Pressure * 0.6 + c.Ambition * 0.2 - c.Caution * 0.3;
        return p < 0.2 ? Stance.Hidden : p < 0.7 ? Stance.ShadowWar : Stance.OpenRevolt;
    }

    public void VoteStance()
    {
        S.StanceSince = S.Day;
        var votes = S.Councillors.GroupBy(Preference).ToDictionary(g => g.Key, g => g.Count());
        if (votes.Count == 0) return;
        int most = votes.Values.Max();
        // A tie goes to the more cautious course
        var winner = votes.Where(v => v.Value == most).Select(v => v.Key).Min();
        if (winner != S.Stance)
        {
            Emit("stance", $"The council votes {votes.GetValueOrDefault(winner)} of {S.Council.Count}: the Guild moves from {S.Stance} to {winner}.");
            S.Stance = winner;
        }
    }

    void Judge()
    {
        foreach (var m in S.Mages.Where(m => m.Active && m.Status != MageStatus.Exiled && m.Defiance > 0).ToList())
        {
            if (m.Defiance >= Cfg.ExileDefiance) VoteExile(m);
            else if (m.Defiance >= Cfg.WarnDefiance && S.Day - m.WarnedDay > 20)
            {
                m.WarnedDay = S.Day;
                m.Loyalty = Math.Max(0, m.Loyalty - 0.05);
                Emit("warned", $"The council warns {m.Name}: the Guild's law binds every mage.", m);
            }
        }
        // Defiance fades slowly for those who keep the law
        foreach (var m in S.Mages.Where(m => m.Defiance > 0 && m.Status != MageStatus.Exiled)) m.Defiance = Math.Max(0, m.Defiance - 0.01);
    }

    /// <summary>The council votes on casting a mage out. Each councillor weighs the law against sympathy for one of their own kind.</summary>
    public bool VoteExile(Mage m)
    {
        int yes = 0, total = 0;
        foreach (var c in S.Councillors)
        {
            if (c.Id == m.Id) continue;
            total++;
            double will = 0.45 + 0.4 * c.Loyalty + (m.Defiance - Cfg.ExileDefiance) * 0.08 - (c.Faction == m.Faction && c.Faction != Faction.Grey ? 0.3 : 0);
            if (will > 0.5) yes++;
        }
        if (total == 0) return false;
        if (yes * 2 > total)
        {
            Exile(m, $"defied the council ({yes} of {total} voted)");
            return true;
        }
        Emit("exile-failed", $"The council is split over {m.Name} ({yes} of {total} for exile). The law will ask again.", m);
        m.Defiance = Cfg.ExileDefiance - 1;
        return false;
    }

    public void Exile(Mage m, string reason)
    {
        if (m.Rank == Rank.Councillor) S.Council.Remove(m.Id);
        var cell = S.CellOf(m);
        Leave(m);
        m.Status = MageStatus.Exiled;
        m.Loyalty = 0;
        // They know the words and the places: change them all
        if (cell != null)
        {
            NewSecrets(cell, cell.Home);
            Emit("cell-rekeyed", $"{cell.Name} changes its words and its meeting place: {m.Name} knew them.", null, cell.SettlementId);
        }
        var hunt = new Hunt { Id = S.NextHuntId++, TargetId = m.Id, StartedDay = S.Day, Reason = reason };
        S.Hunts.Add(hunt);
        Emit("exiled", $"{m.Name} is cast out of the Guild: {reason}. The Guild will hunt them to the end of their days.", m);
        AssignHunters(hunt);
    }

    // ------------------------------------------------------------------ hunts

    void AssignHunters(Hunt h)
    {
        var target = S.Get(h.TargetId);
        if (target == null) return;
        var busy = S.Hunts.Where(x => !x.Closed).SelectMany(x => x.Hunters).ToHashSet();
        var pick = S.Mages
            .Where(m => m.Status == MageStatus.Hidden && m.Rank >= Rank.Adept && m.Rank < Rank.Councillor && !busy.Contains(m.Id) && m.Id != target.Id)
            .OrderByDescending(m => m.Power + m.Loyalty * 0.5)
            .Take(3).ToList();
        h.Hunters = pick.Select(m => m.Id).ToList();
        if (pick.Count > 0) Emit("hunt", $"{string.Join(", ", pick.Select(m => m.Name))} are sent after {target.Name}.", target);
    }

    void Hunts()
    {
        foreach (var h in S.Hunts.Where(h => !h.Closed))
        {
            var target = S.Get(h.TargetId);
            if (target == null || target.Status == MageStatus.Dead || target.Status == MageStatus.Captured)
            {
                h.Closed = true;
                Emit("hunt-over", $"The hunt for {target?.Name ?? "an exile"} is over.", target);
                continue;
            }
            h.Hunters.RemoveAll(id => S.Get(id) is not Mage x || !x.Active || x.Status == MageStatus.Exiled);
            if (h.Hunters.Count == 0) AssignHunters(h);
        }
    }

    // ------------------------------------------------------------------ tolerant realms

    void Advisors(Dictionary<int, Settlement> known)
    {
        foreach (var (ruler, standing) in S.Standing.ToList())
        {
            bool tolerant = known.Values.Any(s => s.Ruler == ruler && s.Tolerant);
            if (S.Advisors.TryGetValue(ruler, out var advisorId))
            {
                var adv = S.Get(advisorId);
                if (!tolerant || adv == null || !adv.Active || adv.Status == MageStatus.Exiled)
                {
                    S.Advisors.Remove(ruler);
                    S.Standing[ruler] = Math.Min(standing, 0.5);
                    Emit("advisor-lost", $"The mage at the court of {ruler} is gone; the welcome there has cooled.", adv);
                }
                continue;
            }
            if (!tolerant || standing < Cfg.AdvisorStanding) continue;
            var there = known.Values.Where(s => s.Ruler == ruler).Select(s => s.Id).ToHashSet();
            var candidate = S.Mages
                .Where(m => m.Status == MageStatus.Hidden && m.SettlementId is int sid && there.Contains(sid) && m.Faction != Faction.Ember && m.Rank >= Rank.Adept)
                .OrderByDescending(m => m.Power + m.Alignment * 0.3)
                .FirstOrDefault();
            if (candidate == null) continue;
            S.Advisors[ruler] = candidate.Id;
            candidate.Suspicion = 0;
            Emit("seat-offered", $"{candidate.Name} is welcomed openly at the court of {ruler} and offered a seat on its council.", candidate);
        }
    }

    // ------------------------------------------------------------------ reports from the world

    public void ReportDeath(long mageId, string cause)
    {
        if (S.Get(mageId) is Mage m && m.Status != MageStatus.Dead) Die(m, cause);
    }

    void Die(Mage m, string cause)
    {
        m.Status = MageStatus.Dead;
        Leave(m);
        S.Council.Remove(m.Id);
        Emit("died", $"{m.Name} is dead ({cause}).", m);
        if (cause.Contains("order", StringComparison.OrdinalIgnoreCase)) S.Pressure = Math.Min(1, S.Pressure + 0.15);
    }

    /// <summary>The Order has taken a mage alive. Under questioning, an incautious one gives up their cell.</summary>
    public void ReportCaptured(long mageId, Settlement? where)
    {
        if (S.Get(mageId) is not Mage m || !m.Active) return;
        var cell = S.CellOf(m);
        m.Status = MageStatus.Captured;
        Leave(m);
        S.Council.Remove(m.Id);
        S.Pressure = Math.Min(1, S.Pressure + 0.2);
        Emit("captured", $"{m.Name} is taken by the Order.", m);
        if (cell != null && rng.Chance(1 - m.Caution * 0.8)) Compromise(cell, where);
    }

    /// <summary>The mod saw a mage carry out a deed in the world (a spell that landed). Logged for admins and other mods.</summary>
    public void ReportDeed(long mageId, Deed deed)
    {
        if (S.Get(mageId) is Mage m) Emit("did-" + deed.ToString().ToLowerInvariant(), $"{m.Name} {DeedText(deed)}.", m);
    }

    static string DeedText(Deed d) => d switch
    {
        Deed.Heal => "mends someone's wounds in secret",
        Deed.Curse => "lays a curse on one of the Order",
        Deed.Assassinate => "strikes down one of the Order",
        Deed.Raid => "fights the Order openly",
        Deed.Drop => "visits a dead drop",
        Deed.Hunt => "closes on an exile",
        _ => d.ToString().ToLowerInvariant(),
    };

    public void ReportSighting(long mageId, V3 pos)
    {
        foreach (var h in S.Hunts.Where(h => !h.Closed && h.TargetId == mageId)) h.LastKnown = pos;
    }

    public void ReportTaint(long mageId, double taint)
    {
        if (S.Get(mageId) is Mage m) m.Taint = taint;
    }

    /// <summary>A player gave a cell's pass-phrase correctly. True if it is the current phrase of some cell.</summary>
    public Cell? CheckPhrase(string text)
    {
        string t = Normalize(text);
        return S.Cells.FirstOrDefault(c => Normalize(c.Phrase.Challenge) == t);
    }

    public static string Normalize(string s) => new string(s.ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch) || ch == ' ').ToArray()).Trim();
}
