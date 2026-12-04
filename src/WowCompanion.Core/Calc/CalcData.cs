using Microsoft.Data.Sqlite;

namespace WowCompanion.Core.Calc;

/// <summary>One spell effect with what the calculator needs, including the class mask talents match on.</summary>
public sealed record EffectRow(
    int SpellId, int Index, int Effect, int Aura, double BasePoints, double Variance, double SpellCoefficient,
    double ApCoefficient, int PeriodMs, int TriggerSpell, int Misc0, int[] Mask)
{
    /// <summary>Targets a chain effect jumps to (Chain Heal: 3), 0 or 1 for one target.</summary>
    public int ChainTargets { get; init; }
    /// <summary>Implicit target (SpellEffect.ImplicitTarget[0]); party heals use 132 or 33.</summary>
    public int Target { get; init; }
    /// <summary>SpellEffect.MiscValue[1]: the stat for "% of a stat" auras (174, 175).</summary>
    public int Misc1 { get; init; }
    /// <summary>How many times the effect's spell stacks (Vengeance: 5); 0 when it doesn't.</summary>
    public int SpellMaxStacks { get; init; }
}

public sealed record GearItem(
    int Id, string Name, int Quality, int IconId, int InventoryType, int Armor,
    IReadOnlyList<ItemStat> Stats, IReadOnlyList<int> EquipSpells)
{
    public int DelayMs { get; init; }
    public double DamageMin { get; init; }
    public double DamageMax { get; init; }
    public int DamageSchool { get; init; }
    /// <summary>"Chance on hit" spells.</summary>
    public IReadOnlyList<int> OnHitSpells { get; init; } = [];
    public bool IsWeapon => DelayMs > 0 && DamageMax > 0;
}

public sealed record CalcSpell(
    int Id, string Name, string Rank, int SchoolMask, int CastMs, int DurationMs, int PowerCost, int PowerCostPct,
    int GcdMs, int SpellLevel, int IconId, int[] Mask)
{
    /// <summary>Heals or shields (direct heals, heals over time, absorbs).</summary>
    public bool Heals { get; init; }
    /// <summary>Deals damage.</summary>
    public bool Damages { get; init; }
    /// <summary>The longer of the spell's own and its category's cooldown, ms.</summary>
    public int CooldownMs { get; init; }
    public string Description { get; init; } = "";
}

public sealed record RaceInfo(int Id, string Name);

/// <summary>A set bonus your gear has on: the set, how many pieces it takes, its spell and what it does.</summary>
public sealed record ActiveSetBonus(string SetName, int Pieces, int Threshold, int SpellId, string Text)
{
    /// <summary>As a talent: its stats go on the sheet and its spell modifiers into the spell math.</summary>
    public TalentSpell AsTalent() => new(SpellId, 1, $"{SetName} ({Threshold})");
}

/// <summary>Read-only queries for gear sets and the calculator.</summary>
public sealed class CalcDataService(string databasePath)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false,
    }.ToString();

    public IReadOnlyList<RaceInfo> GetRaces()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name FROM races WHERE playable = 1 ORDER BY id";
        var result = new List<RaceInfo>();
        using var r = command.ExecuteReader();
        while (r.Read()) result.Add(new RaceInfo(r.GetInt32(0), r.GetString(1)));
        return result;
    }

    public int GetInventoryType(int itemId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT inventory_type FROM items WHERE id = $id";
        command.Parameters.AddWithValue("$id", itemId);
        return Convert.ToInt32(command.ExecuteScalar() ?? 0);
    }

    public IReadOnlyList<GearItem> GetGearItems(IReadOnlyCollection<int> itemIds)
    {
        if (itemIds.Count == 0) return [];
        using var connection = Open();

        var equip = new Dictionary<int, List<int>>();
        var onHit = new Dictionary<int, List<int>>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"SELECT item_id, spell_id, trigger_type FROM item_effects WHERE trigger_type IN (1, 2) AND item_id IN {In(command, itemIds)}";
            using var r = command.ExecuteReader();
            while (r.Read())
            {
                var target = r.GetInt32(2) == 1 ? equip : onHit;
                if (!target.TryGetValue(r.GetInt32(0), out var list)) target[r.GetInt32(0)] = list = [];
                list.Add(r.GetInt32(1));
            }
        }

        var result = new List<GearItem>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"""
                SELECT id, name, quality, icon_file_id, inventory_type, armor, stats, delay_ms, dmg_min, dmg_max, dmg_school
                FROM items WHERE id IN {In(command, itemIds)}
                """;
            using var r = command.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt32(0);
                result.Add(new GearItem(id, r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
                    ParseStats(r.GetString(6)), equip.GetValueOrDefault(id) ?? new List<int>())
                {
                    DelayMs = r.GetInt32(7),
                    DamageMin = r.GetDouble(8),
                    DamageMax = r.GetDouble(9),
                    DamageSchool = r.GetInt32(10),
                    OnHitSpells = onHit.GetValueOrDefault(id) ?? new List<int>(),
                });
            }
        }
        return result;
    }

    /// <summary>Effects of the given spells, plus the effects of any spells they trigger.</summary>
    public Dictionary<int, List<EffectRow>> GetEffects(IReadOnlyCollection<int> spellIds)
    {
        var result = new Dictionary<int, List<EffectRow>>();
        var pending = spellIds.Where(id => id > 0).Distinct().ToList();
        using var connection = Open();
        for (var round = 0; round < 2 && pending.Count > 0; round++)
        {
            var next = new List<int>();
            foreach (var chunk in pending.Chunk(400))
            {
                using var command = connection.CreateCommand();
                command.CommandText = $"""
                    SELECT e.spell_id, e.idx, e.effect, e.aura, e.base_points, e.variance, e.sp_coef, e.ap_coef,
                           e.period_ms, e.trigger_spell, e.misc0, e.class_mask, e.chain_targets, e.target, e.misc1,
                           COALESCE((SELECT s.max_stacks FROM spells s WHERE s.id = e.spell_id), 0)
                    FROM spell_effects e WHERE e.spell_id IN {In(command, chunk)}
                    ORDER BY e.spell_id, e.idx
                    """;
                using var r = command.ExecuteReader();
                while (r.Read())
                {
                    var row = new EffectRow(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetDouble(4),
                        r.GetDouble(5), r.GetDouble(6), r.GetDouble(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10),
                        ParseMask(r.GetString(11)))
                    {
                        ChainTargets = r.GetInt32(12),
                        Target = r.GetInt32(13),
                        Misc1 = r.GetInt32(14),
                        SpellMaxStacks = r.GetInt32(15),
                    };
                    if (!result.TryGetValue(row.SpellId, out var list)) result[row.SpellId] = list = [];
                    list.Add(row);
                    if (row.TriggerSpell > 0 && !result.ContainsKey(row.TriggerSpell)) next.Add(row.TriggerSpell);
                }
            }
            pending = next.Distinct().Where(id => !result.ContainsKey(id)).ToList();
        }
        return result;
    }

    // Effects the calculator works out: damage (direct, weapon strikes, DoTs, channels) and healing (direct heals,
    // heals over time, also as area auras like Tranquility, and absorb shields).
    private const string DamageEffects = "(e.effect IN (2, 17, 31, 58, 121) OR (e.effect = 6 AND e.aura IN (3, 23)))";
    private const string HealEffects = "(e.effect = 10 OR (e.effect IN (6, 35) AND e.aura IN (8, 69)))";

    /// <summary>
    /// Damage and healing spells of a class learned by the given level, every rank, highest rank first per name.
    /// </summary>
    public IReadOnlyList<CalcSpell> GetCalcSpells(int classId, int level)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT s.id, s.name, s.rank, s.school_mask, s.cast_ms, s.duration_ms, s.power_cost, s.power_cost_pct,
                   s.gcd_ms, s.spell_level, s.icon_file_id, s.class_mask,
                   max(s.cooldown_ms, s.category_cooldown_ms), s.description,
                   EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND {HealEffects}),
                   EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND {DamageEffects})
            FROM spells s
            WHERE s.class_id = $c AND s.spell_level <= $level
              -- WoW Forever's own ranks (Holy Shock rank 1) are a class spell with only a dummy effect, plus damage
              -- and heal parts with the same name and rank that aren't marked as class spells.
              AND (s.is_class_spell = 1 OR (s.rank <> '' AND EXISTS (SELECT 1 FROM spells p
                   WHERE p.is_class_spell = 1 AND p.class_id = s.class_id AND p.name = s.name AND p.rank = s.rank)))
              AND EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND ({DamageEffects} OR {HealEffects}))
            ORDER BY s.name, s.spell_level DESC, s.id DESC
            """;
        command.Parameters.AddWithValue("$c", classId);
        command.Parameters.AddWithValue("$level", level);

        var result = new List<CalcSpell>();
        using var r = command.ExecuteReader();
        while (r.Read())
        {
            result.Add(new CalcSpell(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4),
                r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10),
                ParseMask(r.GetString(11)))
            {
                CooldownMs = r.GetInt32(12),
                Description = r.GetString(13),
                Heals = r.GetInt64(14) != 0,
                Damages = r.GetInt64(15) != 0,
            });
        }
        return result;
    }

    /// <summary>
    /// A spell you press, as the rotation needs it: cast time, cooldown, global cooldown, cost and duration.
    /// </summary>
    public sealed record CastSpell(int Id, string Name, string Rank, int CastMs, int CooldownMs, int GcdMs, int PowerCost,
        int PowerCostPct, int DurationMs, int SpellLevel)
    {
        public string Description { get; init; } = "";
        public int[] Mask { get; init; } = [];
    }

    /// <summary>
    /// The class spells you press up to this level (they have a cast time, a cooldown, a cost or a global cooldown).
    /// WoW Forever splits some spells into the one you press and separate damage and heal parts of the same name and
    /// rank (Holy Shock, Consecration): the rotation takes the cost and cooldown from the one you press.
    /// </summary>
    public IReadOnlyList<CastSpell> GetCastSpells(int classId, int level)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, rank, cast_ms, max(cooldown_ms, category_cooldown_ms), gcd_ms, power_cost, power_cost_pct,
                   duration_ms, spell_level, description, class_mask
            FROM spells
            WHERE class_id = $c AND is_class_spell = 1 AND spell_level <= $level
              AND (cast_ms > 0 OR cooldown_ms > 0 OR category_cooldown_ms > 0 OR power_cost > 0 OR power_cost_pct > 0 OR gcd_ms > 0)
            ORDER BY name, spell_level DESC, id DESC
            """;
        command.Parameters.AddWithValue("$c", classId);
        command.Parameters.AddWithValue("$level", level);
        var result = new List<CastSpell>();
        using var r = command.ExecuteReader();
        while (r.Read())
            result.Add(new CastSpell(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
                r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9)) { Description = r.GetString(10), Mask = ParseMask(r.GetString(11)) });
        return result;
    }

    /// <summary>The set bonuses these items turn on (each set counted once per piece worn).</summary>
    public List<ActiveSetBonus> GetSetBonuses(IReadOnlyCollection<int> itemIds)
    {
        var result = new List<ActiveSetBonus>();
        var ids = itemIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return result;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            WITH worn AS (SELECT p.set_id, count(DISTINCT p.item_id) AS pieces FROM item_set_items p
                          WHERE p.item_id IN {In(command, ids)} GROUP BY p.set_id)
            SELECT t.name, w.pieces, b.threshold, b.spell_id, COALESCE(NULLIF(s.description, ''), s.name, '')
            FROM worn w JOIN item_sets t ON t.id = w.set_id
            JOIN item_set_bonuses b ON b.set_id = w.set_id AND b.threshold <= w.pieces
            LEFT JOIN spells s ON s.id = b.spell_id
            ORDER BY t.name, b.threshold
            """;
        using var r = command.ExecuteReader();
        while (r.Read())
            result.Add(new ActiveSetBonus(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4)));
        return result;
    }

    /// <summary>Per spell name, the ranks among the given spells ("" for a spell without ranks).</summary>
    public Dictionary<string, HashSet<string>> SpellRanks(IReadOnlyCollection<int> ids)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (ids.Count == 0) return result;
        using var connection = Open();
        foreach (var chunk in ids.Distinct().Chunk(400))
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT name, rank FROM spells WHERE id IN {In(command, chunk)}";
            using var r = command.ExecuteReader();
            while (r.Read())
            {
                if (!result.TryGetValue(r.GetString(0), out var ranks)) result[r.GetString(0)] = ranks = new HashSet<string>(StringComparer.Ordinal);
                ranks.Add(r.GetString(1));
            }
        }
        return result;
    }

    /// <summary>
    /// How many times a cast's damage spell hits when the cast is a periodic area or aura that fires another spell
    /// (WoW Forever's Consecration: an 8 second area hitting with a separate damage spell every second): duration /
    /// period, or 1.
    /// </summary>
    public int Ticks(int castSpellId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.duration_ms, e.period_ms FROM spells s JOIN spell_effects e ON e.spell_id = s.id
            WHERE s.id = $id AND e.effect = 6 AND e.period_ms > 0 AND s.duration_ms > 0 LIMIT 1
            """;
        command.Parameters.AddWithValue("$id", castSpellId);
        using var r = command.ExecuteReader();
        return r.Read() ? Math.Max(1, r.GetInt32(0) / Math.Max(1, r.GetInt32(1))) : 1;
    }

    /// <summary>
    /// Spells by id or by name (any class, procs too: Seal of Command's hit, a weapon's proc), for checking fights
    /// recorded in game. By name: every rank, highest level first.
    /// </summary>
    public IReadOnlyList<CalcSpell> GetCalcSpellsFor(IReadOnlyCollection<int> ids, IReadOnlyCollection<string> names)
    {
        var result = new List<CalcSpell>();
        if (ids.Count == 0 && names.Count == 0) return result;
        using var connection = Open();
        using var command = connection.CreateCommand();
        var byName = new List<string>();
        var i = 0;
        foreach (var name in names)
        {
            command.Parameters.AddWithValue($"$n{i}", name);
            byName.Add($"$n{i++}");
        }
        command.CommandText = $"""
            SELECT s.id, s.name, s.rank, s.school_mask, s.cast_ms, s.duration_ms, s.power_cost, s.power_cost_pct,
                   s.gcd_ms, s.spell_level, s.icon_file_id, s.class_mask,
                   max(s.cooldown_ms, s.category_cooldown_ms), s.description,
                   EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND {HealEffects}),
                   EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND {DamageEffects})
            FROM spells s
            WHERE (s.id IN {(ids.Count > 0 ? In(command, ids) : "(0)")}
                   {(byName.Count > 0 ? $"OR s.name IN ({string.Join(",", byName)})" : "")})
              AND EXISTS (SELECT 1 FROM spell_effects e WHERE e.spell_id = s.id AND ({DamageEffects} OR {HealEffects}))
            ORDER BY s.name, s.spell_level DESC, s.id DESC
            """;
        using var r = command.ExecuteReader();
        while (r.Read())
        {
            result.Add(new CalcSpell(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4),
                r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10),
                ParseMask(r.GetString(11)))
            {
                CooldownMs = r.GetInt32(12),
                Description = r.GetString(13),
                Heals = r.GetInt64(14) != 0,
                Damages = r.GetInt64(15) != 0,
            });
        }
        return result;
    }

    /// <summary>
    /// The spells among these that you cast yourself (a cooldown or a cost): talents like Divine Favor, whose effect
    /// is only there for the next spell after you press it, so the calculator doesn't count it as always on.
    /// </summary>
    public IReadOnlySet<int> ActiveSpells(IReadOnlyCollection<int> ids)
    {
        var result = new HashSet<int>();
        if (ids.Count == 0) return result;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT id FROM spells WHERE id IN {In(command, ids)}
              AND (cooldown_ms > 0 OR category_cooldown_ms > 0 OR power_cost > 0 OR power_cost_pct > 0 OR cast_ms > 0)
            """;
        using var r = command.ExecuteReader();
        while (r.Read()) result.Add(r.GetInt32(0));
        return result;
    }

    private static int[] ParseMask(string text)
    {
        var parts = text.Split(',');
        var mask = new int[4];
        for (var i = 0; i < 4 && i < parts.Length; i++) int.TryParse(parts[i], out mask[i]);
        return mask;
    }

    private static List<ItemStat> ParseStats(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split(':'))
            .Where(p => p.Length == 2 && int.TryParse(p[0], out _) && int.TryParse(p[1], out _))
            .Select(p => new ItemStat(int.Parse(p[0]), int.Parse(p[1])))
            .ToList();

    private static string In(SqliteCommand command, IEnumerable<int> ids)
    {
        var names = new List<string>();
        foreach (var id in ids)
        {
            var name = "$p" + names.Count;
            command.Parameters.AddWithValue(name, id);
            names.Add(name);
        }
        return "(" + (names.Count == 0 ? "NULL" : string.Join(',', names)) + ")";
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
