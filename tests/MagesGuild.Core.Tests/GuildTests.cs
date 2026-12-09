using MagesGuild.Core;

namespace MagesGuild.Core.Tests;

public class GuildTests
{
    static List<Settlement> Towns(bool tolerantKingdom = false) => new()
    {
        new Settlement { Id = 1, Name = "Ashford", Center = new V3(0, 110, 0), Ruler = "order", Inquisition = 0.7, Children = 8 },
        new Settlement { Id = 2, Name = "Millbrook", Center = new V3(300, 110, 50), Ruler = "order", Inquisition = 0.5, Children = 5 },
        new Settlement { Id = 3, Name = "Freehold", Center = new V3(-400, 110, 200), Ruler = "kingdom:1", Tolerant = tolerantKingdom, Inquisition = 0.2, Children = 6 },
        new Settlement { Id = 4, Name = "Fenwick", Center = new V3(100, 110, -500), Ruler = "commune:1", Inquisition = 0.1, Children = 3 },
    };

    static Guild NewGuild(int seed = 42, GuildConfig? cfg = null, List<Settlement>? towns = null)
    {
        var g = new Guild(new GuildState { Seed = seed }, cfg ?? new GuildConfig());
        g.Found(new V3(5000, 120, 5000), towns ?? Towns());
        return g;
    }

    [Fact]
    public void Founding_seats_a_balanced_council_and_hides_a_cell_in_every_town()
    {
        var g = NewGuild();
        Assert.Equal(7, g.S.Council.Count);
        Assert.InRange(g.Balance, -0.25, 0.25);
        Assert.Contains(g.S.Councillors, c => c.Faction == Faction.Lantern);
        Assert.Contains(g.S.Councillors, c => c.Faction == Faction.Ember);
        Assert.Equal(4, g.S.Cells.Count);
        Assert.All(g.S.Cells, c =>
        {
            Assert.InRange(c.Members.Count, 2, 6);
            Assert.False(string.IsNullOrEmpty(c.Phrase.Challenge));
            Assert.False(string.IsNullOrEmpty(c.Phrase.Response));
            Assert.NotEmpty(c.Drops);
        });
        Assert.NotNull(g.S.ArchmageId);
    }

    [Fact]
    public void Twenty_mages_at_the_start_split_between_holding_and_cells_in_balance()
    {
        var g = NewGuild();
        Assert.Equal(20, g.S.Mages.Count);
        int inCells = g.S.Cells.Sum(c => c.Members.Count);
        Assert.Equal(10, inCells);
        Assert.Equal(3, g.S.Mages.Count(m => m.CellId == null && !g.S.Council.Contains(m.Id)));
        var outside = g.S.Mages.Where(m => !g.S.Council.Contains(m.Id)).ToList();
        int light = outside.Count(m => m.Alignment > 0), dark = outside.Count(m => m.Alignment < 0);
        Assert.InRange(light - dark, -2, 2);

        // With no settlements yet, everyone waits at the holding
        var lone = NewGuild(towns: new List<Settlement>());
        Assert.Equal(20, lone.S.Mages.Count);
        Assert.Empty(lone.S.Cells);

        // Configurable
        var big = NewGuild(cfg: new GuildConfig { FoundingMages = 40 });
        Assert.Equal(40, big.S.Mages.Count);
    }

    [Fact]
    public void Every_mage_good_or_evil_is_in_the_guild()
    {
        var g = NewGuild(seed: 7);
        Assert.Contains(g.S.Mages, m => m.Faction == Faction.Lantern && m.CellId != null);
        Assert.Contains(g.S.Mages, m => m.Faction == Faction.Ember && m.CellId != null);
    }

    [Fact]
    public void A_vacant_seat_goes_to_the_candidate_who_restores_balance()
    {
        var g = NewGuild();
        // Remove the most saintly councillor: the council now leans dark
        var saint = g.S.Councillors.OrderByDescending(c => c.Alignment).First();
        g.ReportDeath(saint.Id, "old age");
        g.S.Council.Remove(saint.Id);
        double leaning = g.Balance;
        Assert.True(leaning < 0, "removing the saint should tip the council dark");

        // Two candidates: a powerful dark magister and a slightly weaker light one
        foreach (var m in g.S.Mages.Where(m => m.Rank == Rank.Magister)) m.Rank = Rank.Adept;
        var dark = g.S.Mages.First(m => m.Rank == Rank.Adept && m.CellId != null);
        var light = g.S.Mages.Last(m => m.Rank == Rank.Adept && m.CellId != null && m.Id != dark.Id);
        dark.Rank = light.Rank = Rank.Magister;
        dark.Alignment = -0.8; dark.Power = 0.9;
        light.Alignment = 0.7; light.Power = 0.75;

        var elected = g.Elect();
        Assert.Same(light, elected);
        Assert.Equal(Rank.Councillor, light.Rank);
        Assert.Null(light.CellId);
        Assert.True(Math.Abs(g.Balance) < Math.Abs(leaning));
    }

    [Fact]
    public void A_dark_council_under_pressure_votes_for_war_and_a_tie_goes_to_caution()
    {
        var g = NewGuild();
        foreach (var c in g.S.Councillors) { c.Alignment = -0.9; c.Caution = 0.1; c.Ambition = 0.9; }
        g.S.Pressure = 0.6;
        g.VoteStance();
        Assert.Equal(Stance.OpenRevolt, g.S.Stance);

        foreach (var (c, i) in g.S.Councillors.Select((c, i) => (c, i)))
        {
            c.Alignment = i % 2 == 0 ? 0.9 : -0.9; c.Caution = 0.5; c.Ambition = 0.5;
        }
        g.S.Pressure = 0;
        // 4 light (Hidden) vs 3 dark: light wins
        g.VoteStance();
        Assert.Equal(Stance.Hidden, g.S.Stance);
    }

    [Fact]
    public void Raiding_while_the_council_says_hide_ends_in_exile_and_a_hunt()
    {
        var g = NewGuild();
        g.S.Stance = Stance.Hidden;
        var rogue = g.S.Mages.First(m => m.CellId != null && m.Rank < Rank.Councillor);
        var cell = g.S.CellOf(rogue)!;
        string oldPhrase = cell.Phrase.Challenge;
        var oldSpot = cell.MeetingSpot;
        foreach (var c in g.S.Councillors) { c.Loyalty = 0.9; c.Alignment = 0.6; }
        rogue.Alignment = -0.9;
        rogue.Defiance = 6;

        Assert.True(g.VoteExile(rogue));
        Assert.Equal(MageStatus.Exiled, rogue.Status);
        Assert.Null(rogue.CellId);
        var hunt = Assert.Single(g.S.Hunts);
        Assert.Equal(rogue.Id, hunt.TargetId);
        Assert.NotEmpty(hunt.Hunters);
        Assert.DoesNotContain(rogue.Id, hunt.Hunters);
        Assert.True(cell.Phrase.Challenge != oldPhrase || cell.MeetingSpot != oldSpot, "the exile's cell must change its secrets");
        Assert.Contains(g.S.Log, e => e.Kind == "exiled");
    }

    [Fact]
    public void Sympathy_from_their_own_side_can_save_a_defier()
    {
        var g = NewGuild();
        var defier = g.S.Mages.First(m => m.CellId != null);
        defier.Alignment = -0.8;
        defier.Defiance = 5;
        foreach (var c in g.S.Councillors) { c.Alignment = -0.7; c.Loyalty = 0.3; }
        Assert.False(g.VoteExile(defier));
        Assert.NotEqual(MageStatus.Exiled, defier.Status);
        Assert.Contains(g.S.Log, e => e.Kind == "exile-failed");
    }

    [Fact]
    public void Defiance_builds_up_from_forbidden_deeds_and_the_council_acts()
    {
        var g = NewGuild(seed: 3);
        g.S.Stance = Stance.Hidden;
        var hothead = g.S.Mages.First(m => m.CellId != null && g.S.Cells.Any(c => c.Id == m.CellId && c.SettlementId == 1));
        hothead.Alignment = -1; hothead.Ambition = 1; hothead.Loyalty = 0; hothead.Caution = 1;
        foreach (var c in g.S.Councillors) { c.Loyalty = 0.95; c.Alignment = 0.5; c.Caution = 0.9; c.Ambition = 0; }
        var towns = Towns();
        for (int d = 0; d < 400 && hothead.Status != MageStatus.Exiled; d++) { g.Tick(towns); g.S.Stance = Stance.Hidden; }
        Assert.Equal(MageStatus.Exiled, hothead.Status);
    }

    [Fact]
    public void Careless_witchcraft_under_the_inquisition_gets_a_mage_named_and_they_flee()
    {
        var towns = Towns();
        towns[0].Inquisition = 1;
        var g = NewGuild(towns: towns);
        var healer = g.S.Mages.First(m => m.SettlementId == 1);
        healer.Alignment = 1; healer.Caution = 0;
        for (int d = 0; d < 600 && healer.Status == MageStatus.Hidden; d++) g.Tick(towns);
        Assert.Equal(MageStatus.Exposed, healer.Status);
        g.Tick(towns);
        Assert.Null(healer.SettlementId);
        Assert.Contains(g.S.Log, e => e.Kind == "exposed" && e.MageId == healer.Id);
    }

    [Fact]
    public void Good_works_in_a_tolerant_realm_earn_a_seat_at_its_council()
    {
        var towns = Towns(tolerantKingdom: true);
        var g = NewGuild(towns: towns);
        var cell = g.S.Cells.First(c => c.SettlementId == 3);
        foreach (var id in cell.Members) { var m = g.S.Get(id)!; m.Alignment = 0.9; m.Rank = Rank.Adept; m.Power = 0.6; }
        for (int d = 0; d < 800 && !g.S.Advisors.ContainsKey("kingdom:1"); d++) g.Tick(towns);
        Assert.True(g.S.Advisors.ContainsKey("kingdom:1"), $"standing reached {g.S.Standing.GetValueOrDefault("kingdom:1"):0.00}");
        Assert.Contains(g.S.Log, e => e.Kind == "seat-offered");
    }

    [Fact]
    public void An_intolerant_realm_never_seats_a_mage()
    {
        var towns = Towns(tolerantKingdom: false);
        var g = NewGuild(towns: towns);
        for (int d = 0; d < 600; d++) g.Tick(towns);
        Assert.Empty(g.S.Advisors);
    }

    [Fact]
    public void A_captured_careless_mage_gives_up_the_cell()
    {
        var g = NewGuild();
        var m = g.S.Mages.First(x => x.CellId != null);
        var cell = g.S.CellOf(m)!;
        m.Caution = 0;
        string before = cell.Phrase.Challenge + cell.MeetingSpot;
        g.ReportCaptured(m.Id, Towns().First(t => t.Id == cell.SettlementId));
        Assert.Equal(MageStatus.Captured, m.Status);
        Assert.NotEqual(before, cell.Phrase.Challenge + cell.MeetingSpot);
        Assert.True(g.S.Pressure > 0);
    }

    [Fact]
    public void The_hunt_ends_when_the_exile_dies()
    {
        var g = NewGuild();
        var m = g.S.Mages.First(x => x.CellId != null);
        g.Exile(m, "test");
        g.ReportSighting(m.Id, new V3(1, 2, 3));
        Assert.Equal(new V3(1, 2, 3), g.S.Hunts[0].LastKnown);
        g.ReportDeath(m.Id, "hunted down");
        g.Tick(Towns());
        Assert.True(g.S.Hunts[0].Closed);
    }

    [Fact]
    public void Hunters_spend_their_days_hunting()
    {
        var g = NewGuild();
        var m = g.S.Mages.First(x => x.CellId != null);
        g.Exile(m, "test");
        var hunter = g.S.Get(g.S.Hunts[0].Hunters[0])!;
        Assert.Equal(Deed.Hunt, g.ChooseDeed(hunter, null));
    }

    [Fact]
    public void Pass_phrases_match_regardless_of_case_and_punctuation()
    {
        var g = NewGuild();
        var cell = g.S.Cells[0];
        string said = cell.Phrase.Challenge.ToUpperInvariant().Replace(".", "!!");
        Assert.Same(cell, g.CheckPhrase(said));
        Assert.Null(g.CheckPhrase("Good morning to you"));
    }

    [Fact]
    public void Teachers_find_apprentices_and_full_cells_send_founders_to_empty_towns()
    {
        var towns = Towns();
        towns.Add(new Settlement { Id = 5, Name = "Newtown", Center = new V3(900, 110, 900), Ruler = "none", Inquisition = 0.1, Children = 4 });
        var g = NewGuild(towns: towns.Take(4).ToList());
        foreach (var m in g.S.Mages.Where(x => x.CellId != null)) { m.Alignment = 0.6; m.Rank = Rank.Magister; m.Caution = 1; }
        for (int d = 0; d < 1500; d++) g.Tick(towns);
        Assert.Contains(g.S.Log, e => e.Kind == "apprentice");
        Assert.Contains(g.S.Cells, c => c.SettlementId == 5);
    }

    [Fact]
    public void The_same_seed_tells_the_same_story()
    {
        string Run()
        {
            var g = NewGuild(seed: 99);
            var t = Towns();
            for (int d = 0; d < 300; d++) g.Tick(t);
            return string.Join("\n", g.S.Log.Select(e => e.Text));
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Ten_years_of_history_run_without_the_council_emptying()
    {
        var towns = Towns(tolerantKingdom: true);
        var g = NewGuild(seed: 2024, towns: towns);
        for (int d = 0; d < 1080; d++)
        {
            g.Tick(towns);
            Assert.True(g.S.Council.Count >= g.S.Seats - 1, $"day {d}: only {g.S.Council.Count} seats filled");
        }
        Assert.Contains(g.S.Mages, m => m.Status == MageStatus.Hidden);
    }
}
