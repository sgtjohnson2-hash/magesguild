namespace MagesGuild.Core;

/// <summary>Names, cover trades, pass-phrases and hiding places. All invented for this mod.</summary>
public static class Lore
{
    public static readonly string[] MaleNames =
    {
        "Aldous", "Benedek", "Caspar", "Dorian", "Edric", "Fennick", "Gideon", "Hollis", "Ivo", "Jasper",
        "Kester", "Lorcan", "Morrow", "Nym", "Osric", "Percival", "Quill", "Rowan", "Silas", "Thaddeus",
        "Ulric", "Vesper", "Wystan", "Yorick", "Zeb", "Ambrose", "Corwin", "Ellis", "Lucan", "Tobias"
    };

    public static readonly string[] FemaleNames =
    {
        "Agatha", "Briony", "Celandine", "Daphne", "Elspeth", "Fern", "Gwendolyn", "Hester", "Isolde", "Juniper",
        "Kestrel", "Linnet", "Maud", "Nell", "Odile", "Prudence", "Rosalind", "Sabine", "Tamsin", "Ursula",
        "Viveka", "Wren", "Yara", "Zinnia", "Albreda", "Clemency", "Ermengarde", "Ida", "Morwenna", "Thea"
    };

    public static readonly string[] Surnames =
    {
        "Ashdown", "Blackthorn", "Candlewick", "Duskmere", "Elderleigh", "Fairweather", "Greymantle", "Hawkmoor",
        "Ivywood", "Larkspur", "Mallow", "Nightingale", "Oakhollow", "Pennywhistle", "Quenby", "Ravenscroft",
        "Saltmarsh", "Thistledown", "Underhill", "Vane", "Whitlock", "Yarrow", "Hollowell", "Marrow", "Tallow"
    };

    /// <summary>What the neighbours think a hidden mage does for a living.</summary>
    public static readonly string[] Covers =
    {
        "herbalist", "midwife", "scribe", "candlemaker", "weaver", "beekeeper", "potter", "tinker",
        "shepherd", "miller's widow", "copyist", "bonesetter", "brewer", "chandler", "dyer", "gravedigger"
    };

    public static readonly string[] HoldingNames =
    {
        "the Hollow Library", "Lanternfall", "the Quiet Tower", "Grey Harbour", "the Moonwell", "Ashenvale Keep"
    };

    public static readonly string[] CellNames =
    {
        "the Wick", "the Spindle", "the Inkwell", "the Thimble", "the Hearthstone", "the Bellrope", "the Lamp",
        "the Quill", "the Kettle", "the Loom", "the Key", "the Mortar", "the Bramble", "the Lantern Shard"
    };

    // Challenge and response come in matched pairs: a stranger has to know the second half
    public static readonly (string challenge, string response)[] Phrases =
    {
        ("The well runs deep this year.", "Deeper than the priests would like."),
        ("Have you seen my grey cat?", "She sleeps by the cold hearth."),
        ("The candles burn short tonight.", "But the wick is long."),
        ("Rain before the harvest.", "And frost after the sermon."),
        ("My grandmother kept bees.", "Bees remember everything."),
        ("Is the ferry running?", "Only for those who can pay in silver and silence."),
        ("The bell rang twelve.", "It rang thirteen for those who listen."),
        ("I lost a thimble here.", "Thimbles turn up where they are needed."),
        ("The owl was loud last night.", "Owls keep better counsel than men."),
        ("Ink stains the fingers.", "And knowledge stains the soul."),
        ("Bread rises in the dark.", "So do other things."),
        ("The river is low.", "The stones underneath are old.")
    };

    public static readonly string[] Signs =
    {
        "touches the left eyebrow with two fingers",
        "turns a ring three times",
        "taps the heart twice with a closed hand",
        "draws a small circle in the dust with a shoe",
        "presses thumb to the inside of the wrist",
        "folds a sleeve back once"
    };

    public static readonly string[] MeetingHints =
    {
        "the root cellar under the old mill", "the hollow oak past the last field", "the dry well behind the chapel",
        "the ruined shrine by the stream", "the hayloft over the cattle barn", "the stone circle on the hill",
        "the cave mouth under the falls", "the graveyard's oldest crypt"
    };

    public static readonly string[] DropHints =
    {
        "under the loose stone in the bridge", "inside the split fence post", "behind the shrine's offering bowl",
        "in the crook of the lightning-struck tree", "beneath the third step of the well", "in the empty beehive",
        "under the milestone", "inside the scarecrow's hat"
    };
}
