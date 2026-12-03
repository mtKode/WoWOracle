using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WowCompanion.Core;
using WowCompanion.Core.Calc;

namespace WowCompanion.Desktop;

/// <summary>A recorded fight in the Calculator's Fights list.</summary>
public sealed record FightRow(Fight Fight, string Title, string Meta, string Tip);

/// <summary>Game next to calculator: one line of the fight summary.</summary>
public sealed record FightSummaryRow(string Label, string Game, string App, string Diff, bool IsOff);

/// <summary>One spell (or melee hand) of a fight: what it did in game and what the calculator expects.</summary>
public sealed record FightSpellRow(string Name, string Uses, string Hit, string Crit, string Miss, string Damage, string Diff,
    bool IsOff, string Tip);

/// <summary>
/// Calculator page, "Fights": fights the addon recorded (addon 0.14+), each replayed through the calculator with the
/// gear, talents and buffs you had: the damage the calculator expects for the same casts next to what the game did,
/// over the whole fight and in the first seconds (burst), and spell by spell (average hit, crit, miss) to show where
/// the two part.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Burst: the damage in the first this many seconds.</summary>
    private const double BurstSeconds = 6;

    private readonly FightStore _fightStore = new(paths.UserDbPath);
    private List<Fight> _fights = [];

    public ObservableCollection<FightRow> FightRows { get; } = [];
    public ObservableCollection<FightSummaryRow> FightSummary { get; } = [];
    public ObservableCollection<FightSummaryRow> FightSheet { get; } = [];
    public ObservableCollection<FightSpellRow> FightSpells { get; } = [];
    public ObservableCollection<string> FightNotes { get; } = [];

    /// <summary>The Calculator page shows recorded fights instead of the calculator.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowCalcMain))] private bool _showCalcFights;
    public bool ShowCalcMain
    {
        get => !ShowCalcFights;
        set { if (value) ShowCalcFights = false; }
    }

    [ObservableProperty] private FightRow? _selectedFightRow;
    /// <summary>Add up every fight with the same gear and talents (more hits: steadier crit and miss numbers).</summary>
    [ObservableProperty] private bool _fightCombine;
    /// <summary>Price the casts with your in-game character sheet (AP, crit, spell power, hit) instead of the calculator's.</summary>
    [ObservableProperty] private bool _fightGameSheet;
    [ObservableProperty] private bool _fightVsPlayers = true;
    [ObservableProperty] private bool _fightVsMobs = true;
    [ObservableProperty] private string _fightTitle = "";
    [ObservableProperty] private string _fightListNote = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFight))] private string _fightSubtitle = "";
    public bool HasFight => SelectedFightRow is not null;

    partial void OnShowCalcFightsChanged(bool value)
    {
        if (value) LoadFights();
    }

    partial void OnSelectedFightRowChanged(FightRow? value)
    {
        OnPropertyChanged(nameof(HasFight));
        ShowFight();
    }

    partial void OnFightCombineChanged(bool value) => ShowFight();
    partial void OnFightGameSheetChanged(bool value) => ShowFight();
    partial void OnFightVsPlayersChanged(bool value) => LoadFights();
    partial void OnFightVsMobsChanged(bool value) => LoadFights();

    /// <summary>New fights from the addon's file into user.sqlite (called on start and when the file changes).</summary>
    private void ImportFights(IEnumerable<string> addonTexts)
    {
        try
        {
            var fights = addonTexts.SelectMany(t => AddonSavedData.Blocks(t, Fight.Marker)).Select(Fight.Parse).OfType<Fight>().ToList();
            if (fights.Count == 0) return;
            var added = _fightStore.Save(fights);
            if (added == 0) return;
            Log($"Fights from the game: {added} new (Calculator, Fights).", "addon");
            if (ShowCalcFights) LoadFights();
        }
        catch (Exception ex)
        {
            Log("Couldn't read the recorded fights: " + ex.Message, "warn");
        }
    }

    private void LoadFights()
    {
        var keep = SelectedFightRow?.Fight.Key;
        try { _fights = _fightStore.All(); }
        catch (Exception) { _fights = []; }
        FightRows.Clear();
        var inv = CultureInfo.InvariantCulture;
        foreach (var fight in _fights)
        {
            if (fight.VsPlayer ? !FightVsPlayers : !FightVsMobs) continue;
            var target = fight.MainTarget;
            var vs = target is null ? "" : $" · vs {target.Name}" + (target.IsPlayer
                ? $" ({ClassTitle(target.ClassFile)}, player)"
                : target.Level > 0 ? $" ({target.Level})" : target.Level < 0 ? " (boss)" : "");
            var targets = fight.Targets.Count > 1 ? $" +{fight.Targets.Count - 1} more" : "";
            var when = fight.When;
            var whenText = when.Date == DateTime.Today ? when.ToString("HH:mm", inv)
                : when.Date == DateTime.Today.AddDays(-1) ? "yesterday " + when.ToString("HH:mm", inv)
                : when.ToString("d MMM HH:mm", inv);
            var meta = $"{whenText} · {fight.Length.ToString("0", inv)} s · {Compact(fight.Damage)} dmg · {fight.Dps.ToString("0", inv)} DPS";
            var tip = $"{fight.Character}, {fight.Zone}\n{fight.Events.Count(e => e.Kind == 'C')} casts, {fight.Events.Count(e => e.IsHit)} hits" +
                      (fight.Buffs.Count > 0 ? $"\nBuffs: {string.Join(", ", fight.Buffs.Select(b => b.Name).Take(12))}" : "");
            FightRows.Add(new FightRow(fight, (fight.Zone.Length > 0 ? fight.Zone : "Somewhere") + vs + targets, meta, tip));
        }
        FightListNote = _fights.Count == 0
            ? "No fights yet. The addon (0.14+) records every fight on its own: fight something for 15 seconds or more, then /osync."
            : $"{FightRows.Count} of {_fights.Count} recorded fights. Long fights (15 s+) against one target compare best.";
        SelectedFightRow = FightRows.FirstOrDefault(r => r.Fight.Key == keep) ?? FightRows.FirstOrDefault();
    }

    [RelayCommand]
    private void DeleteFight()
    {
        if (SelectedFightRow is not { } row) return;
        _fightStore.Delete(row.Fight.Key);
        var index = FightRows.IndexOf(row);
        LoadFights();
        if (FightRows.Count > 0) SelectedFightRow = FightRows[Math.Clamp(index, 0, FightRows.Count - 1)];
    }

    private static string ClassTitle(string classFile) =>
        classFile.Length == 0 ? "?" : classFile[..1] + classFile[1..].ToLowerInvariant();

    private static string Compact(double v) =>
        v >= 10_000 ? (v / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k" : Math.Round(v).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>A character as a fight recorded it: sheet, gear by slot, talent spells.</summary>
    private sealed record FightCharacter(CharacterSheet Sheet, CharacterSheet OwnSheet, Dictionary<int, GearItem> Gear,
        List<TalentSpell> Talents, IReadOnlyDictionary<int, List<EffectRow>> Effects, string Points, List<string> Notes);

    private FightCharacter? CharacterOf(Fight fight)
    {
        if (_calcData is null || _talentService is null || fight.Loadout is not { } export) return null;
        var notes = new List<string>();
        var (classId, raceId, level) = (export.ClassId, export.RaceId, export.Level);
        if (raceId <= 0) raceId = Races.FirstOrDefault(r => string.Equals(r.Name, export.RaceName, StringComparison.OrdinalIgnoreCase))?.Id ?? 0;

        // Gear as it was, with random bonuses and enchants.
        var slots = export.Items.ToDictionary(i => i.Slot, i => i.ItemId);
        var bonuses = export.Items.Where(i => i.BonusStats.Length > 0)
            .ToDictionary(i => i.Slot, i => (IReadOnlyList<ItemStat>)GearSetService.ParseStats(i.BonusStats));
        var enchants = export.Items.Where(i => i.Enchant > 0).ToDictionary(i => i.Slot, i => i.Enchant);
        var gear = GearFromSlots(slots, bonuses, enchants);
        var missing = export.Items.Where(i => !gear.ContainsKey(i.Slot)).Select(i => i.Name).ToList();
        if (missing.Count > 0) notes.Add($"Not in this game build's data, left out: {string.Join(", ", missing)}.");

        // Talents as they were.
        var warnings = new List<string>();
        var ranks = TalentCode.MapByName(_talentService.GetTrees(classId), export.Talents.Select(t => (t.Name, t.Rank)), warnings);
        var (talents, points, cast) = TalentSpellsFromRanks(classId, ranks);
        notes.AddRange(warnings);
        if (cast.Count > 0) notes.Add($"Talents you cast aren't counted as always on: {string.Join(", ", cast)}.");

        var items = gear.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        var effects = _calcData.GetEffects(items.SelectMany(x => x.EquipSpells.Concat(x.OnHitSpells)).Concat(talents.Select(t => t.SpellId)).ToList());

        // Buffs the calculator knows, by name.
        var buffs = new List<Buff>();
        foreach (var (_, name) in fight.Buffs)
            if (BuffFor(name) is { } buff && !buffs.Contains(buff)) buffs.Add(buff);

        double?[] naked = [null, null, null, null, null];
        try
        {
            if (_baseStats.Find(classId, raceId, level) is { } found) naked = found.Stats.Select(v => (double?)v).ToArray();
        }
        catch (Exception) { } // no recorded base stats: the estimate is used
        CharacterSheet Sheet(IEnumerable<Buff> with) => StatEngine.Compute(new CharacterInput
        {
            ClassId = classId,
            RaceId = raceId,
            Level = level,
            NakedStats = naked,
            Gear = items,
            Talents = talents,
            Buffs = with.ToList(),
            Effects = effects,
        });
        var own = Sheet(buffs);
        var sheet = own;
        if (FightGameSheet && GameSheetBuff(fight.GameStats, own) is { } game) sheet = Sheet(buffs.Append(game));
        if (buffs.Count > 0) notes.Add($"Buffs counted: {string.Join(", ", buffs.Select(b => b.Name))}.");
        return new FightCharacter(sheet, own, gear, talents, effects, points, notes);
    }

    /// <summary>The calculator's buff for a buff name seen in game (Greater Blessing of Kings → Blessing of Kings).</summary>
    private static Buff? BuffFor(string auraName)
    {
        var name = auraName.Replace("Greater ", "", StringComparison.Ordinal).Trim();
        name = name switch
        {
            "Gift of the Wild" => "Mark of the Wild",
            "Arcane Intellect" => "Arcane Brilliance",
            "Prayer of Fortitude" => "Power Word: Fortitude",
            "Prayer of Spirit" => "Divine Spirit",
            _ => name,
        };
        return BuffCatalog.All.FirstOrDefault(b =>
        {
            var plain = b.Name.Split(" (")[0];
            return string.Equals(plain, name, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static double GameStat(IReadOnlyDictionary<string, string> stats, string key) =>
        double.TryParse(stats.GetValueOrDefault(key) ?? "", NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

    /// <summary>What the in-game sheet has beyond the calculator's, as a buff (so the casts use the game's numbers).</summary>
    private static Buff? GameSheetBuff(IReadOnlyDictionary<string, string> stats, CharacterSheet own)
    {
        var effects = new List<(Stat, double)>();
        void Add(Stat stat, string key, double ours)
        {
            var game = GameStat(stats, key);
            if (!double.IsNaN(game) && Math.Abs(game - ours) > 0.01) effects.Add((stat, game - ours));
        }
        Add(Stat.AttackPower, "ap", own.AttackPower);
        Add(Stat.RangedAttackPower, "rap", own.RangedAttackPower);
        Add(Stat.MeleeCritPct, "crit", own.MeleeCrit);
        Add(Stat.MeleeHitPct, "hit", own.MeleeHit);
        Add(Stat.SpellHitPct, "spellhit", own.SpellHit);
        Add(Stat.SpellCritPct, "scrit", own.SpellCrit);
        Add(Stat.SpellPower, "sp", Enumerable.Range(1, 6).Max(own.SpellPowerFor));
        return effects.Count == 0 ? null : new Buff("game_sheet", "Your in-game sheet", "", effects);
    }

    /// <summary>What the calculator expects of one spell row: per use, normal hit, tick, crit and miss chance.</summary>
    private sealed record Expectation(double PerUse, double Hit, double Tick, double Crit, double Miss, bool Physical, string Source);

    private Dictionary<string, Expectation> Expectations(IReadOnlyList<SpellTally> rows, FightCharacter c, int level, int levelDiff)
    {
        var result = new Dictionary<string, Expectation>(StringComparer.Ordinal);
        if (_calcData is null) return result;
        var mainHand = c.Gear.GetValueOrDefault(GearSlots.MainHand) is { IsWeapon: true } mh ? mh : null;
        var offHand = c.Gear.GetValueOrDefault(GearSlots.OffHand) is { IsWeapon: true } oh ? oh : null;
        var ranged = c.Gear.GetValueOrDefault(18) is { IsWeapon: true } rg ? rg : null;
        var dual = mainHand is not null && offHand is not null;

        foreach (var row in rows.Where(r => r.Melee || r.Ranged))
        {
            var weapon = row.Ranged ? ranged : row.Name.Contains("off hand", StringComparison.Ordinal) ? offHand : mainHand;
            if (weapon is null) continue;
            var swing = WeaponEngine.Swing(weapon, c.Sheet, weapon == offHand, row.Ranged, dual, levelDiff);
            result[row.Name] = new Expectation(swing.Expected, swing.Avg, 0, swing.Crit, swing.Miss, true, weapon.Name);
        }

        var spellRows = rows.Where(r => !r.Melee && !r.Ranged).ToList();
        if (spellRows.Count == 0) return result;
        var found = _calcData.GetCalcSpellsFor(spellRows.Where(r => r.SpellId > 0).Select(r => r.SpellId).ToList(),
            spellRows.Select(r => r.Name).ToList());
        var effects = _calcData.GetEffects(found.Select(s => s.Id).Concat(c.Talents.Select(t => t.SpellId)).ToList());
        foreach (var row in spellRows)
        {
            // The exact spell when the game gave its id, else the highest rank of that name you could have.
            var spell = found.FirstOrDefault(s => s.Id == row.SpellId)
                        ?? found.Where(s => s.Name == row.Name && s.SpellLevel <= level).OrderByDescending(s => s.SpellLevel).FirstOrDefault()
                        ?? found.FirstOrDefault(s => s.Name == row.Name);
            if (spell is null) continue;
            var r = DamageEngine.Compute(spell, effects, c.Sheet, c.Talents, levelDiff, mainHand, ranged);
            if (r.ExpectedPerCast <= 0) continue;
            result[row.Name] = new Expectation(r.ExpectedPerCast, r.DirectAvg, r.TickAvg, r.CritChance, 100 - r.LandChance, r.Physical,
                spell.Rank.Length > 0 ? $"{spell.Name} ({spell.Rank})" : spell.Name);
        }
        return result;
    }

    /// <summary>The calculator's damage for a tally: its uses times the expected damage per use.</summary>
    private static double Expected(SpellTally row, Expectation e) =>
        (row.Melee || row.Ranged ? row.Attempts : row.Uses) * e.PerUse;

    private void ShowFight()
    {
        try { ShowFightCore(); }
        catch (Exception ex)
        {
            FightNotes.Add("Couldn't price this fight: " + ex.Message);
            Log("Couldn't price a recorded fight: " + ex, "warn");
        }
    }

    private void ShowFightCore()
    {
        FightSummary.Clear();
        FightSheet.Clear();
        FightSpells.Clear();
        FightNotes.Clear();
        FightTitle = "";
        FightSubtitle = "";
        if (SelectedFightRow is not { } selected) return;
        var fight = selected.Fight;
        var inv = CultureInfo.InvariantCulture;
        FightTitle = selected.Title;

        if (CharacterOf(fight) is not { } c || fight.Loadout is not { } export)
        {
            FightSubtitle = "This fight has no gear and talents with it (the addon saves them once it has seen your character: log in once with addon 0.14+).";
            return;
        }

        // Fights to add up: this one, or every fight with the same gear and talents (same character).
        var fights = FightCombine
            ? _fights.Where(f => f.LoadoutKey == fight.LoadoutKey && f.Character == fight.Character && (f.VsPlayer ? FightVsPlayers : FightVsMobs)).ToList()
            : [fight];
        var length = fights.Sum(f => f.Length);
        var all = SpellTally.Merge(fights.Select(f => SpellTally.From(f.Events)));
        var burst = SpellTally.Merge(fights.Select(f => SpellTally.From(f.Events, BurstSeconds)));

        var target = fight.MainTarget;
        var levelDiff = target is null ? 0 : target.Level <= 0 ? 3 : Math.Clamp(target.Level - export.Level, 0, 3);
        var expect = Expectations(all, c, export.Level, levelDiff);

        FightSubtitle = $"{fight.Character}, level {export.Level} {export.RaceName} {export.ClassName}" +
                        (c.Points.Length > 0 ? $", talents {c.Points}" : "") +
                        $" · target {TargetOptions[levelDiff].ToLowerInvariant()}" +
                        (fights.Count > 1 ? $" · {fights.Count} fights with this gear and talents, {length.ToString("0", inv)} s in all" : "");

        // ----- summary: whole fight, per second, burst -----
        string N(double v) => Math.Round(v).ToString("N0", inv);
        string Pct(double game, double app) => app <= 0 ? "" : ((game / app - 1) * 100).ToString("+0;-0;0", inv) + "%";
        bool Off(double game, double app) => app > 0 && Math.Abs(game / app - 1) > 0.10;
        double Priced(IEnumerable<SpellTally> rows) => rows.Where(r => expect.ContainsKey(r.Name)).Sum(r => (double)r.Damage);
        double AppFor(IEnumerable<SpellTally> rows) => rows.Where(r => expect.ContainsKey(r.Name)).Sum(r => Expected(r, expect[r.Name]));

        var gameAll = Priced(all);
        var appAll = AppFor(all);
        var gameBurst = Priced(burst);
        var appBurst = AppFor(burst);
        var total = all.Sum(r => (double)r.Damage);
        FightSummary.Add(new FightSummaryRow("Damage", N(gameAll), N(appAll), Pct(gameAll, appAll), Off(gameAll, appAll)));
        if (length > 0)
            FightSummary.Add(new FightSummaryRow($"Per second ({length.ToString("0", inv)} s)", N(gameAll / length), N(appAll / length),
                Pct(gameAll, appAll), Off(gameAll, appAll)));
        FightSummary.Add(new FightSummaryRow($"Burst (first {BurstSeconds:0} s{(fights.Count > 1 ? " of each" : "")})", N(gameBurst), N(appBurst),
            Pct(gameBurst, appBurst), Off(gameBurst, appBurst)));
        var unpriced = all.Where(r => !expect.ContainsKey(r.Name) && r.Damage > 0).ToList();
        if (unpriced.Count > 0 && total > 0)
            FightNotes.Add($"The calculator prices {(gameAll / total * 100).ToString("0", inv)}% of your damage. Not in it yet: " +
                           string.Join(", ", unpriced.Select(r => $"{r.Name} {N(r.Damage)}")) + ".");

        // ----- the sheet: game vs calculator (the calculator's own, before "use the in-game sheet") -----
        var stats = fight.GameStats;
        void SheetRow(string label, string key, double app, bool percent)
        {
            var game = GameStat(stats, key);
            if (double.IsNaN(game)) return;
            var f = percent ? "0.00" : "0";
            var diff = game - app;
            FightSheet.Add(new FightSummaryRow(label, game.ToString(f, inv) + (percent ? "%" : ""), app.ToString(f, inv) + (percent ? "%" : ""),
                Math.Abs(diff) < (percent ? 0.05 : 0.5) ? "" : diff.ToString(percent ? "+0.00;-0.00" : "+0;-0", inv) + (percent ? "%" : ""),
                percent ? Math.Abs(diff) >= 0.5 : app > 0 && Math.Abs(diff / app) > 0.03));
        }
        var own = c.OwnSheet;
        SheetRow("Attack power", "ap", own.AttackPower, false);
        SheetRow("Melee crit", "crit", own.MeleeCrit, true);
        SheetRow("Melee hit", "hit", own.MeleeHit, true);
        SheetRow("Spell power", "sp", Enumerable.Range(1, 6).Max(own.SpellPowerFor), false);
        SheetRow("Spell crit", "scrit", own.SpellCrit, true);
        SheetRow("Spell hit", "spellhit", own.SpellHit, true);
        SheetRow("Healing power", "heal", own.HealingPower, false);

        // ----- per spell -----
        string Pair(double game, double app, string f) => $"{game.ToString(f, inv)} / {(app > 0 || f.Contains('%') ? app.ToString(f, inv) : "—")}";
        foreach (var row in all)
        {
            expect.TryGetValue(row.Name, out var e);
            var hitText = row.Hits > 0 ? Pair(row.AvgHit, e?.Hit ?? 0, "0")
                : row.Ticks > 0 ? "tick " + Pair(row.AvgTick, e?.Tick ?? 0, "0") : "";
            var landed = row.Hits + row.Crits + row.Glancing;
            var critText = landed > 0 ? $"{row.CritPct.ToString("0", inv)}% / {(e is null ? "—" : e.Crit.ToString("0", inv) + "%")}" : "";
            var missText = row.Attempts > 0 ? $"{row.MissPct.ToString("0", inv)}% / {(e is null ? "—" : e.Miss.ToString("0", inv) + "%")}" : "";
            var app = e is null ? 0 : Expected(row, e);
            var tip = e is null
                ? $"{row.Name}: the calculator doesn't price this yet."
                : $"{row.Name}, priced as {e.Source}: {N(e.PerUse)} expected per {(row.Melee || row.Ranged ? "swing" : "use")}." +
                  (landed > 0 ? $"\n{landed} landed ({row.Crits} crits{(row.Glancing > 0 ? $", {row.Glancing} glancing" : "")}), {row.Misses} missed." : "") +
                  (row.Ticks > 0 ? $"\n{row.Ticks} ticks." : "") +
                  (row.PartlyResisted > 0 ? $"\n{row.PartlyResisted} hits partly resisted (counted at their full size above)." : "") +
                  (landed is > 0 and < 20 ? "\nFew hits: the crit and miss numbers are rough." : "");
            FightSpells.Add(new FightSpellRow(row.Name, row.Uses.ToString(inv), hitText, critText, missText,
                $"{N(row.Damage)} / {(e is null ? "—" : N(app))}", e is null ? "" : Pct(row.Damage, app), e is not null && Off(row.Damage, app), tip));
        }

        // ----- what the numbers don't include -----
        var physical = all.Where(r => expect.TryGetValue(r.Name, out var e) && e.Physical && r.Hits > 0).ToList();
        if (physical.Count > 0 && !(target?.IsPlayer ?? false))
        {
            var hit = physical.Sum(r => r.HitDamage);
            var app = physical.Sum(r => r.Hits * expect[r.Name].Hit);
            if (app > 0 && hit < app)
                FightNotes.Add($"Physical hits are {((1 - hit / app) * 100).ToString("0", inv)}% lower in game: that's mostly the target's armor, which the calculator doesn't count yet.");
        }
        var glancing = all.Sum(r => r.Glancing);
        if (glancing > 0) FightNotes.Add($"{glancing} glancing blows (white hits on a higher-level target do less): the calculator doesn't count them yet.");
        if (target?.IsPlayer == true) FightNotes.Add("Against a player: their armor and resistances aren't known, so physical hits and partial resists will run lower in game.");
        if (FightGameSheet) FightNotes.Add("Priced with your in-game character sheet: a gap left is in the spell math, not the stats.");
        foreach (var note in c.Notes) FightNotes.Add(note);
    }
}
