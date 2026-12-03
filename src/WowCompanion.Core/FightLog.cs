using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace WowCompanion.Core;

/// <summary>Someone (or something) you hit in a recorded fight.</summary>
public sealed record FightTarget(int Index, string Kind, int Id, string Name, int Level, string ClassFile, bool IsPlayer, string Classification);

/// <summary>One of your casts in a recorded fight: when (seconds since it started), which spell, at which target.</summary>
public sealed record FightCast(double T, int SpellId, string Spell, int Target);

/// <summary>Your damage (or healing) with one spell in a recorded fight, from the game's damage meter.</summary>
public sealed record FightSpellDamage(int SpellId, string Spell, long Damage);

/// <summary>
/// A fight the WoWOracle addon recorded (addon 0.14.1+): from entering to leaving combat, with your gear, talents and
/// in-game character sheet as it started, the enemies you targeted, your casts with their times, and once it was over
/// your damage and healing per spell from the game's damage meter (addons can't read the combat log on this client;
/// healing from addon 0.14.3, without overhealing).
/// </summary>
public sealed record Fight(
    string Key, long Time, double Length, string Zone, IReadOnlyList<(int Id, string Name)> Buffs,
    CharacterExport? Loadout, IReadOnlyList<FightTarget> Targets, IReadOnlyList<FightCast> Casts,
    IReadOnlyList<FightSpellDamage> Spells, IReadOnlyList<FightSpellDamage> Heals, string Text)
{
    public const string Marker = "!WOWORACLE-FIGHT";

    public string Character => Loadout?.Name ?? "";
    public IReadOnlyDictionary<string, string> GameStats => Loadout?.Stats ?? new Dictionary<string, string>();
    public long Damage => Spells.Sum(s => s.Damage);
    public double Dps => Length > 0 ? Damage / Length : 0;
    public long Healing => Heals.Sum(s => s.Damage);
    public double Hps => Length > 0 ? Healing / Length : 0;
    public DateTime When => DateTimeOffset.FromUnixTimeSeconds(Time).LocalDateTime;

    /// <summary>The same gear and talents (the fight's own export lines), to group fights.</summary>
    public string LoadoutKey { get; init; } = "";

    /// <summary>The enemy you cast at most (else the first you targeted).</summary>
    public FightTarget? MainTarget
    {
        get
        {
            var top = Casts.Where(c => c.Target > 0).GroupBy(c => c.Target).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            return Targets.FirstOrDefault(t => t.Index == top) ?? Targets.FirstOrDefault();
        }
    }

    public bool VsPlayer => MainTarget?.IsPlayer == true;

    public static Fight? Parse(string text)
    {
        if (!text.StartsWith(Marker, StringComparison.Ordinal)) return null;
        var inv = CultureInfo.InvariantCulture;
        long time = 0;
        double length = 0, meter = 0;
        string zone = "";
        var buffs = new List<(int, string)>();
        var targets = new List<FightTarget>();
        var casts = new List<FightCast>();
        var spells = new List<FightSpellDamage>();
        var heals = new List<FightSpellDamage>();
        var loadout = new StringBuilder("!WOWORACLE 1\n");
        var loadoutOnly = new StringBuilder();
        foreach (var raw in text.Replace("\r", "").Split('\n').Skip(1))
        {
            var eq = raw.IndexOf('=');
            if (eq <= 0) continue;
            var key = raw[..eq];
            var value = raw[(eq + 1)..];
            var p = value.Split(';');
            string S(int i) => i < p.Length ? p[i] : "";
            int I(int i) => int.TryParse(S(i), NumberStyles.Integer, inv, out var v) ? v : 0;
            long L(int i) => long.TryParse(S(i), NumberStyles.Integer, inv, out var v) ? v : 0;
            double D(string v) => double.TryParse(v, NumberStyles.Float, inv, out var d) ? d : 0;
            switch (key)
            {
                case "fight": time = L(0); break;
                case "len": length = D(value); break;
                case "meter": meter = D(value); break;
                case "zone": zone = value.Trim(); break;
                case "build": break;
                case "buffs":
                    foreach (var b in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var colon = b.IndexOf(':');
                        if (colon > 0 && int.TryParse(b[..colon], NumberStyles.Integer, inv, out var id)) buffs.Add((id, b[(colon + 1)..].Trim()));
                    }
                    break;
                case "tgt" when p.Length >= 7:
                    targets.Add(new FightTarget(I(0), S(1), I(2), S(3).Trim(), I(4), S(5), I(6) == 1, S(7)));
                    break;
                case "e" when p.Length >= 4 && S(1) == "C":
                    casts.Add(new FightCast(D(S(0)), I(2), S(3).Trim(), p.Length > 10 ? I(10) : 0));
                    break;
                case "e":
                    break;
                case "s" when p.Length >= 3 && L(2) > 0:
                    spells.Add(new FightSpellDamage(I(0), S(1).Trim(), L(2)));
                    break;
                case "h" when p.Length >= 3 && L(2) > 0:
                    heals.Add(new FightSpellDamage(I(0), S(1).Trim(), L(2)));
                    break;
                case "s" or "h":
                    break;
                default:
                    // Everything else is your export's lines (name, class, race, level, items, talents, the sheet).
                    loadout.Append(raw).Append('\n');
                    if (key is "item" or "bonus" or "talent" or "class" or "race" or "level") loadoutOnly.Append(raw).Append('\n');
                    break;
            }
        }
        if (time <= 0 || spells.Count + heals.Count == 0) return null;
        // Addon 0.14.1 saved the whole damage meter session, which in a battleground or dungeon is all of it, not this
        // fight: those can't be compared, so they're left out.
        if (meter > length + 30) return null;
        loadout.Append("!END");
        CharacterImport.TryParse(loadout.ToString(), out var export, out _);
        var name = export?.Name ?? "";
        var loadoutKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(loadoutOnly.ToString())))[..16];
        return new Fight($"{name}:{time}", time, meter > 0 ? meter : length, zone, buffs, export, targets, casts, spells, heals, text)
        {
            LoadoutKey = loadoutKey,
        };
    }
}

/// <summary>What one spell (or auto attack) did in one or more fights: its damage, and the casts that did it.</summary>
public sealed class SpellTally
{
    public required string Name { get; init; }
    public int SpellId { get; set; }
    /// <summary>The spell cast for this damage when it isn't the damage spell itself (Holy Shock, Consecration).</summary>
    public int CastSpellId { get; set; }
    public long Damage { get; set; }
    public int Casts { get; set; }
    /// <summary>Casts in the first seconds of each fight (burst).</summary>
    public int EarlyCasts { get; set; }
    /// <summary>Fight length the damage was done in (for rows without casts: melee, procs).</summary>
    public double Seconds { get; set; }
    /// <summary>The share of the fights' first seconds (burst) in their length: for rows without casts.</summary>
    public double EarlySeconds { get; set; }

    /// <summary>Healing rather than damage.</summary>
    public bool Heal { get; init; }
    /// <summary>White hits (auto attack, auto shot), priced per swing rather than per cast.</summary>
    public bool Melee => !Heal && (SpellId is 6603 or 0 || Name is "Melee" or "Auto Attack");
    public bool Ranged => !Heal && (SpellId == 75 || Name == "Auto Shot");
    public double PerCast => Casts > 0 ? (double)Damage / Casts : 0;
    /// <summary>The game's damage in the first seconds: early casts at the average per cast, else a share of the time.</summary>
    public double EarlyDamage => Casts > 0 ? EarlyCasts * PerCast : Seconds > 0 ? Damage * EarlySeconds / Seconds : 0;

    /// <summary>
    /// Per damage row of a fight, with its casts: the same spell id, else the same name (Holy Shock's cast and its
    /// damage have different ids), else a cast whose name starts the damage's ("Judgement" → "Judgement of Command").
    /// Seal casts don't count: their damage is a proc. With <paramref name="healing"/>, the healing rows.
    /// </summary>
    public static List<SpellTally> From(Fight fight, double earlySeconds, bool healing = false)
    {
        var rows = (healing ? fight.Heals : fight.Spells).GroupBy(s => s.Spell.Length > 0 ? s.Spell : "Spell " + s.SpellId)
            .Select(g => new SpellTally
            {
                Name = g.Key,
                Heal = healing,
                SpellId = g.First().SpellId,
                Damage = g.Sum(s => s.Damage),
                Seconds = fight.Length,
                EarlySeconds = Math.Min(earlySeconds, fight.Length),
            }).ToList();
        foreach (var cast in fight.Casts)
        {
            // A seal's cast puts the seal on; its damage is a proc on your hits, not the cast.
            if (cast.Spell.StartsWith("Seal of ", StringComparison.Ordinal)) continue;
            var row = rows.FirstOrDefault(r => r.SpellId == cast.SpellId && cast.SpellId != 0)
                      ?? rows.FirstOrDefault(r => r.Name == cast.Spell)
                      ?? rows.FirstOrDefault(r => cast.Spell.Length > 0 && r.Name.StartsWith(cast.Spell + " ", StringComparison.Ordinal));
            if (row is null || row.Melee || row.Ranged) continue;
            row.Casts++;
            if (cast.SpellId != row.SpellId && row.CastSpellId == 0) row.CastSpellId = cast.SpellId;
            if (cast.T <= earlySeconds) row.EarlyCasts++;
        }
        return rows.OrderByDescending(r => r.Damage).ToList();
    }

    public static List<SpellTally> Merge(IEnumerable<List<SpellTally>> lists)
    {
        var rows = new Dictionary<string, SpellTally>(StringComparer.Ordinal);
        foreach (var row in lists.SelectMany(l => l))
        {
            if (!rows.TryGetValue(row.Name, out var have))
                rows[row.Name] = have = new SpellTally { Name = row.Name, SpellId = row.SpellId, CastSpellId = row.CastSpellId, Heal = row.Heal };
            if (have.CastSpellId == 0) have.CastSpellId = row.CastSpellId;
            have.Damage += row.Damage;
            have.Casts += row.Casts;
            have.EarlyCasts += row.EarlyCasts;
            have.Seconds += row.Seconds;
            have.EarlySeconds += row.EarlySeconds;
        }
        return rows.Values.OrderByDescending(r => r.Damage).ToList();
    }
}

/// <summary>Recorded fights kept in user.sqlite (the addon keeps only its last 30).</summary>
public sealed class FightStore(string userDatabasePath)
{
    public const int Keep = 500;

    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = userDatabasePath,
        Pooling = false,
    }.ToString();

    /// <summary>Saves fights not stored yet; returns how many were new.</summary>
    public int Save(IEnumerable<Fight> fights)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO fights (key, character, time, data) VALUES ($k, $c, $t, $d)";
        var k = command.Parameters.Add("$k", SqliteType.Text);
        var c = command.Parameters.Add("$c", SqliteType.Text);
        var t = command.Parameters.Add("$t", SqliteType.Integer);
        var d = command.Parameters.Add("$d", SqliteType.Text);
        var added = 0;
        foreach (var fight in fights)
        {
            (k.Value, c.Value, t.Value, d.Value) = (fight.Key, fight.Character, fight.Time, fight.Text);
            added += command.ExecuteNonQuery();
        }
        if (added > 0)
        {
            using var prune = connection.CreateCommand();
            prune.Transaction = transaction;
            prune.CommandText = $"DELETE FROM fights WHERE key NOT IN (SELECT key FROM fights ORDER BY time DESC LIMIT {Keep})";
            prune.ExecuteNonQuery();
        }
        transaction.Commit();
        return added;
    }

    /// <summary>Newest first.</summary>
    public List<Fight> All()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM fights ORDER BY time DESC";
        var list = new List<Fight>();
        using var r = command.ExecuteReader();
        while (r.Read())
            if (Fight.Parse(r.GetString(0)) is { } fight) list.Add(fight);
        return list;
    }

    public void Delete(string key)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM fights WHERE key = $k";
        command.Parameters.AddWithValue("$k", key);
        command.ExecuteNonQuery();
    }
}
