using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace WowCompanion.Core;

/// <summary>Someone (or something) you hit in a recorded fight.</summary>
public sealed record FightTarget(int Index, string Kind, int Id, string Name, int Level, string ClassFile, bool IsPlayer, string Classification);

/// <summary>
/// One line of a recorded fight. Kind: D spell hit, P periodic tick, W melee swing, R ranged auto shot,
/// M spell miss, S swing miss, C cast. Flags: c crit, g glancing, k crushing, o off hand.
/// </summary>
public sealed record FightEvent(double T, char Kind, int SpellId, string Spell, long Amount, string Flags,
    long Resisted, long Blocked, long Absorbed, string Miss, int Target)
{
    public bool Crit => Flags.Contains('c');
    public bool Glancing => Flags.Contains('g');
    public bool OffHand => Flags.Contains('o');
    public bool IsHit => Kind is 'D' or 'P' or 'W' or 'R';
    public bool IsMiss => Kind is 'M' or 'S';
    /// <summary>The spell's row in a breakdown: melee by hand, everything else by name.</summary>
    public string Row => Kind is 'W' or 'S' ? (OffHand ? "Melee (off hand)" : "Melee") : Spell;
}

/// <summary>
/// A fight the WoWOracle addon recorded (addon 0.14+): from entering to leaving combat, with your gear, talents and
/// in-game character sheet as it started, the targets, and every hit, miss and cast of yours.
/// </summary>
public sealed record Fight(
    string Key, long Time, double Length, string Zone, IReadOnlyList<(int Id, string Name)> Buffs,
    CharacterExport? Loadout, IReadOnlyList<FightTarget> Targets, IReadOnlyList<FightEvent> Events, string Text)
{
    public const string Marker = "!WOWORACLE-FIGHT";

    public string Character => Loadout?.Name ?? "";
    public IReadOnlyDictionary<string, string> GameStats => Loadout?.Stats ?? new Dictionary<string, string>();
    public long Damage => Events.Where(e => e.IsHit).Sum(e => e.Amount);
    public double Dps => Length > 0 ? Damage / Length : 0;
    public DateTime When => DateTimeOffset.FromUnixTimeSeconds(Time).LocalDateTime;

    /// <summary>The same gear and talents (the fight's own export lines), to group fights.</summary>
    public string LoadoutKey { get; init; } = "";

    /// <summary>The target you did the most damage to.</summary>
    public FightTarget? MainTarget
    {
        get
        {
            var top = Events.Where(e => e.IsHit && e.Target > 0).GroupBy(e => e.Target)
                .OrderByDescending(g => g.Sum(e => e.Amount)).Select(g => g.Key).FirstOrDefault();
            return Targets.FirstOrDefault(t => t.Index == top) ?? Targets.FirstOrDefault();
        }
    }

    public bool VsPlayer => MainTarget?.IsPlayer == true;

    public static Fight? Parse(string text)
    {
        if (!text.StartsWith(Marker, StringComparison.Ordinal)) return null;
        var inv = CultureInfo.InvariantCulture;
        long time = 0;
        double length = 0;
        string zone = "";
        var buffs = new List<(int, string)>();
        var targets = new List<FightTarget>();
        var events = new List<FightEvent>();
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
            switch (key)
            {
                case "fight": time = L(0); break;
                case "len": length = double.TryParse(value, NumberStyles.Float, inv, out var len) ? len : 0; break;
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
                case "e" when p.Length >= 11 && S(1).Length == 1:
                    events.Add(new FightEvent(double.TryParse(S(0), NumberStyles.Float, inv, out var t) ? t : 0, S(1)[0], I(2), S(3).Trim(),
                        L(4), S(5), L(6), L(7), L(8), S(9), I(10)));
                    break;
                default:
                    // Everything else is your export's lines (name, class, race, level, items, talents, the sheet).
                    loadout.Append(raw).Append('\n');
                    if (key is "item" or "bonus" or "talent" or "class" or "race" or "level") loadoutOnly.Append(raw).Append('\n');
                    break;
            }
        }
        if (time <= 0 || events.Count == 0) return null;
        loadout.Append("!END");
        CharacterImport.TryParse(loadout.ToString(), out var export, out _);
        var name = export?.Name ?? "";
        var loadoutKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(loadoutOnly.ToString())))[..16];
        return new Fight($"{name}:{time}", time, length, zone, buffs, export, targets, events, text) { LoadoutKey = loadoutKey };
    }
}

/// <summary>What one spell (or melee hand) did in one or more fights.</summary>
public sealed class SpellTally
{
    public required string Name { get; init; }
    public int SpellId { get; set; }
    public int Casts { get; set; }
    public int Hits { get; set; }
    public int Crits { get; set; }
    public int Misses { get; set; }
    public int Glancing { get; set; }
    public int Ticks { get; set; }
    public long Damage { get; set; }
    public long HitDamage { get; set; }   // normal (not crit, not glancing) direct hits
    public long CritDamage { get; set; }
    public long TickDamage { get; set; }
    public long Resisted { get; set; }
    /// <summary>Normal hits that were partly resisted (their amount is lower than a full hit).</summary>
    public int PartlyResisted { get; set; }
    public bool Melee { get; set; }
    public bool Ranged { get; set; }

    /// <summary>Direct attempts: hits, crits and misses (ticks don't count).</summary>
    public int Attempts => Hits + Crits + Glancing + Misses;
    /// <summary>Times used: casts the game reported, else attempts, else one per 3 ticks.</summary>
    public int Uses => Casts > 0 ? Casts : Attempts > 0 ? Attempts : Ticks > 0 ? Math.Max(1, Ticks / 3) : 0;
    public double AvgHit => Hits > 0 ? (double)HitDamage / Hits : 0;
    public double AvgCrit => Crits > 0 ? (double)CritDamage / Crits : 0;
    public double AvgTick => Ticks > 0 ? (double)TickDamage / Ticks : 0;
    /// <summary>Crit chance among landed direct hits, percent.</summary>
    public double CritPct => Hits + Crits + Glancing > 0 ? 100.0 * Crits / (Hits + Crits + Glancing) : 0;
    public double MissPct => Attempts > 0 ? 100.0 * Misses / Attempts : 0;

    /// <summary>Per spell (melee by hand), in order of damage, from the events up to a time (null: all).</summary>
    public static List<SpellTally> From(IEnumerable<FightEvent> events, double? until = null)
    {
        var rows = new Dictionary<string, SpellTally>(StringComparer.Ordinal);
        foreach (var e in events)
        {
            if (until is { } u && e.T > u) continue;
            if (e.Row.Length == 0) continue;
            if (!rows.TryGetValue(e.Row, out var row))
                rows[e.Row] = row = new SpellTally { Name = e.Row, SpellId = e.SpellId, Melee = e.Kind is 'W' or 'S', Ranged = e.Kind == 'R' };
            if (row.SpellId == 0 && e.SpellId > 0) row.SpellId = e.SpellId;
            switch (e.Kind)
            {
                case 'C':
                    row.Casts++;
                    break;
                case 'M' or 'S':
                    // Immune, evade and absorbed-in-full aren't misses of the attack itself, but they didn't land.
                    row.Misses++;
                    break;
                case 'P':
                    row.Ticks++;
                    row.TickDamage += e.Amount;
                    row.Damage += e.Amount;
                    break;
                default: // D W R
                    row.Damage += e.Amount;
                    if (e.Crit) { row.Crits++; row.CritDamage += e.Amount; }
                    else if (e.Glancing) row.Glancing++;
                    else
                    {
                        row.Hits++;
                        row.HitDamage += e.Amount + e.Resisted + e.Absorbed + e.Blocked; // the hit before those
                        if (e.Resisted > 0) row.PartlyResisted++;
                    }
                    row.Resisted += e.Resisted;
                    break;
            }
        }
        return rows.Values.Where(r => r.Damage > 0 || r.Attempts > 0).OrderByDescending(r => r.Damage).ToList();
    }

    /// <summary>Adds another fight's tally of the same spell.</summary>
    public void Add(SpellTally o)
    {
        if (SpellId == 0) SpellId = o.SpellId;
        Casts += o.Casts; Hits += o.Hits; Crits += o.Crits; Misses += o.Misses; Glancing += o.Glancing; Ticks += o.Ticks;
        Damage += o.Damage; HitDamage += o.HitDamage; CritDamage += o.CritDamage; TickDamage += o.TickDamage;
        Resisted += o.Resisted; PartlyResisted += o.PartlyResisted;
    }

    public static List<SpellTally> Merge(IEnumerable<List<SpellTally>> lists)
    {
        var rows = new Dictionary<string, SpellTally>(StringComparer.Ordinal);
        foreach (var row in lists.SelectMany(l => l))
        {
            if (!rows.TryGetValue(row.Name, out var have))
                rows[row.Name] = have = new SpellTally { Name = row.Name, SpellId = row.SpellId, Melee = row.Melee, Ranged = row.Ranged };
            have.Add(row);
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
