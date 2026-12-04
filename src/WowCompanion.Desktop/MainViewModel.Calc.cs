using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WowCompanion.Core;
using WowCompanion.Core.Calc;

namespace WowCompanion.Desktop;

/// <summary>A row in the race comparison table.</summary>
public sealed record RaceCompareRow(string Race, string PerCast, string Dps, string Crit, bool IsCurrent);
/// <summary>One spell (or rank) in the spell comparison: per cast, per second, per point of cost, +100 power.</summary>
public sealed record SpellCompareRow(string Name, string PerCast, string PerSec, string PerCost, string Per100Power, bool IsCurrent);

/// <summary>
/// Calculator page. The character (class, race, level, naked stats, buffs) lives here; a gear set is only the
/// items. Talents come from a talent set of the chosen class. Works without gear too.
/// </summary>
public partial class MainViewModel
{
    private bool _loadingCalc;
    private (int ClassId, int Level) _spellListFor;
    private List<CalcSpell> _allCalcSpells = [];
    private CharacterSheet? _sheet;
    private List<TalentSpell> _talentSpells = [];
    /// <summary>The calculator's talents without set bonuses (the sim's gear set comparison adds each set's own).</summary>
    private List<TalentSpell> _baseTalentSpells = [];
    private List<string> _castTalents = [];
    private Dictionary<int, List<EffectRow>> _effects = new();
    private List<GearItem> _calcGear = [];
    private GearItem? _calcMainHand;
    private GearItem? _calcOffHand;
    private GearItem? _calcRanged;
    private bool _characterLoaded;

    public ObservableCollection<SheetRow> SheetLines { get; } = [];
    public ObservableCollection<SheetRow> DamageLines { get; } = [];
    public ObservableCollection<string> DamageModifiers { get; } = [];
    public ObservableCollection<string> CalcNotes { get; } = [];
    public ObservableCollection<BuffToggle> BuffToggles { get; } = [];
    public ObservableCollection<SpellRow> CalcSpells { get; } = [];
    public ObservableCollection<SpellRow> CalcRanks { get; } = [];
    public ObservableCollection<SheetRow> WeaponLines { get; } = [];
    public ObservableCollection<RaceCompareRow> RaceRows { get; } = [];
    public ObservableCollection<SpellCompareRow> SpellRows { get; } = [];
    [ObservableProperty] private bool _hasSpellRows;
    [ObservableProperty] private string _spellCompareTitle = "";
    /// <summary>Compare the ranks of the picked spell instead of every spell of its kind.</summary>
    [ObservableProperty] private bool _compareRanks;
    partial void OnCompareRanksChanged(bool value) => ComputeDamage();
    public IReadOnlyList<string> TargetOptions { get; } = ["Same level", "+1 level", "+2 levels", "+3 levels (boss)"];

    // ----- Character -----
    [ObservableProperty] private ClassInfo? _calcClass;
    [ObservableProperty] private RaceInfo? _calcRace;
    [ObservableProperty] private int _calcLevel = 60;
    [ObservableProperty] private string _nakedStr = "";
    [ObservableProperty] private string _nakedAgi = "";
    [ObservableProperty] private string _nakedSta = "";
    [ObservableProperty] private string _nakedInt = "";
    [ObservableProperty] private string _nakedSpi = "";

    // Gear set used by the calculator; "No gear" is allowed.
    public ObservableCollection<GearSetInfo> CalcGearChoices { get; } = [];
    [ObservableProperty] private GearSetInfo? _calcGearSet;

    // Talent set used by the calculator (remembered per class; defaults to the class's active set).
    public ObservableCollection<TalentSetInfo> CalcTalentSets { get; } = [];
    [ObservableProperty] private TalentSetInfo? _selectedCalcTalentSet;
    private bool _loadingCalcTalents;

    // Saved calculations.
    public ObservableCollection<CalcSnapshotInfo> Snapshots { get; } = [];
    [ObservableProperty] private CalcSnapshotInfo? _selectedSnapshot;
    [ObservableProperty] private string _snapshotName = "";
    [ObservableProperty] private string _snapshotCompare = "";

    [ObservableProperty] private string _calcHeader = "";
    [ObservableProperty] private string _calcTalentLine = "";
    [ObservableProperty] private string _calcFilter = "";
    [ObservableProperty] private SpellRow? _selectedCalcSpell;
    [ObservableProperty] private SpellRow? _selectedCalcRank;
    [ObservableProperty] private bool _hasWeapons;
    [ObservableProperty] private bool _hasRaceRows;
    [ObservableProperty] private string _selectedSpellTitle = "Pick a spell";
    [ObservableProperty] private int _targetLevelDiff = 3;

    private static readonly GearSetInfo NoGear = new(0, "No gear", 0, 0, 60, "");

    partial void OnCurrentViewChanged(AppView value)
    {
        RecordNavigation();
        FlushTalentSave(); // the calculator reads talent sets from disk
        if (value is AppView.Calc or AppView.Gear) Recalculate();
        if (value == AppView.Loot) _ = EnsureLootAsync();
        if (value == AppView.Journal) _ = RefreshJournalAsync(); // the gear set may have changed
        if (value != AppView.Notes) SaveNoteIfDirty();
    }

    partial void OnCalcFilterChanged(string value) => FilterCalcSpells();

    partial void OnSelectedCalcSpellChanged(SpellRow? value)
    {
        // Ranks of the picked spell, highest first; the highest is selected.
        CalcRanks.Clear();
        if (value is not null)
        {
            var ranks = _allCalcSpells.Where(x => x.Name == value.Name).ToList();
            // Holy Shock: each rank is a damage part and a heal part; say which is which.
            var split = ranks.GroupBy(x => x.Rank).Any(g => g.Count() > 1);
            foreach (var s in ranks)
            {
                var label = s.Rank.Length > 0 ? s.Rank : s.Name;
                if (split) label += s.Heals && !s.Damages ? " · heal" : s.Damages && !s.Heals ? " · damage" : "";
                CalcRanks.Add(new SpellRow(s.Id, label, $"level {s.SpellLevel}", s.IconId));
            }
        }
        SelectedCalcRank = CalcRanks.FirstOrDefault();
        ComputeDamage();
    }

    partial void OnSelectedCalcRankChanged(SpellRow? value) => ComputeDamage();

    partial void OnTargetLevelDiffChanged(int value)
    {
        if (_loadingCalc) return;
        _gearSets.SetSetting("calc_target", value.ToString(CultureInfo.InvariantCulture));
        Recalculate();
    }

    partial void OnCalcClassChanged(ClassInfo? value)
    {
        if (_loadingCalc) return;
        LoadNaked();
        RefreshCalcTalentSets();
        SaveCharacter();
    }

    partial void OnCalcRaceChanged(RaceInfo? value)
    {
        if (_loadingCalc) return;
        LoadNaked();
        SaveCharacter();
    }

    partial void OnCalcLevelChanged(int value)
    {
        if (value is < 1 or > 60) { CalcLevel = Math.Clamp(value, 1, 60); return; }
        if (!_loadingCalc) SaveCharacter();
    }

    partial void OnCalcGearSetChanged(GearSetInfo? value)
    {
        if (_loadingCalc) return;
        _gearSets.SetSetting("calc_gear_set", (value?.Id ?? 0).ToString(CultureInfo.InvariantCulture));
        if (FollowGameCharacter(value)) RefreshCalcTalentSets();
        else Recalculate();
    }

    /// <summary>
    /// A gear set from the game (it has your character sheet with it) is a real character: the calculator takes its
    /// class, race and level, and the talent set of the same name. Returns whether anything changed (nothing is
    /// recalculated here).
    /// </summary>
    private bool FollowGameCharacter(GearSetInfo? set)
    {
        if (set is not { Id: > 0, Level: > 0 } || _gearSets.GetSetting($"gamesheet:{set.Id}") is not { Length: > 0 }) return false;
        var cls = TalentClasses.FirstOrDefault(c => c.Id == set.ClassId);
        var race = Races.FirstOrDefault(r => r.Id == set.RaceId);
        if (cls is null || race is null) return false;
        if (CalcClass?.Id == cls.Id && CalcRace?.Id == race.Id && CalcLevel == set.Level) return false;

        var was = _loadingCalc;
        _loadingCalc = true;
        (CalcClass, CalcRace, CalcLevel) = (cls, race, Math.Clamp(set.Level, 1, 60));
        _loadingCalc = was;
        _gearSets.SetSetting("calc_character", string.Join(',', cls.Id, race.Id, CalcLevel));
        if (_talentBuilds.List(cls.Id).FirstOrDefault(t => t.Name == set.Name) is { } talents)
        {
            _gearSets.SetSetting(CalcTalentKey(cls.Id), talents.Id.ToString(CultureInfo.InvariantCulture));
            if (CalcTalentSets.FirstOrDefault(t => t.Id == talents.Id) is { } listed)
            {
                _loadingCalcTalents = true;
                SelectedCalcTalentSet = listed;
                _loadingCalcTalents = false;
            }
        }
        LoadNaked();
        return true;
    }

    partial void OnNakedStrChanged(string value) => NakedChanged();
    partial void OnNakedAgiChanged(string value) => NakedChanged();
    partial void OnNakedStaChanged(string value) => NakedChanged();
    partial void OnNakedIntChanged(string value) => NakedChanged();
    partial void OnNakedSpiChanged(string value) => NakedChanged();

    // Naked stats are remembered per class + race, so switching race shows that race's numbers (or estimates).
    private string NakedKey() => $"naked:{CalcClass?.Id ?? 0}:{CalcRace?.Id ?? 0}";

    private string NakedText() => string.Join(',', NakedStr.Trim(), NakedAgi.Trim(), NakedSta.Trim(), NakedInt.Trim(), NakedSpi.Trim());

    private void NakedChanged()
    {
        if (_loadingCalc) return;
        _gearSets.SetSetting(NakedKey(), NakedText());
        Recalculate();
    }

    private void LoadNaked()
    {
        var parts = (_gearSets.GetSetting(NakedKey()) ?? "").Split(',');
        string Part(int i) => i < parts.Length ? parts[i] : "";
        var was = _loadingCalc;
        _loadingCalc = true;
        (NakedStr, NakedAgi, NakedSta, NakedInt, NakedSpi) = (Part(0), Part(1), Part(2), Part(3), Part(4));
        _loadingCalc = was;
    }

    private void SaveCharacter()
    {
        _gearSets.SetSetting("calc_character",
            string.Join(',', CalcClass?.Id ?? 0, CalcRace?.Id ?? 0, CalcLevel));
        Recalculate();
    }

    /// <summary>First visit: restore the last character, gear choice, buffs and target.</summary>
    private void LoadCharacter()
    {
        _loadingCalc = true;
        var saved = (_gearSets.GetSetting("calc_character") ?? "").Split(',');
        int Saved(int i, int fallback) => i < saved.Length && int.TryParse(saved[i], out var v) && v > 0 ? v : fallback;

        CalcClass = TalentClasses.FirstOrDefault(c => c.Id == Saved(0, 0)) ?? SelectedTalentClass ?? TalentClasses.FirstOrDefault();
        CalcRace = Races.FirstOrDefault(r => r.Id == Saved(1, 0))
                   ?? Races.FirstOrDefault(r => CalcClass is null || CharacterBase.CanBe(CalcClass.Id, r.Id))
                   ?? Races.FirstOrDefault();
        CalcLevel = Saved(2, 60);
        TargetLevelDiff = int.TryParse(_gearSets.GetSetting("calc_target"), out var target) ? Math.Clamp(target, 0, 3) : 3;

        var on = (_gearSets.GetSetting("calc_buffs") ?? "").Split(',').ToHashSet();
        BuffToggles.Clear();
        foreach (var buff in BuffCatalog.All)
            BuffToggles.Add(new BuffToggle(buff, BuffsChanged) { IsOn = on.Contains(buff.Key) });

        LoadNaked();
        RefreshCalcGearChoices();
        _loadingCalc = false;
        _characterLoaded = true;
        FollowGameCharacter(CalcGearSet); // your character may have levelled since
        RefreshCalcTalentSets();
    }

    /// <summary>"No gear" plus every gear set; keeps the remembered choice.</summary>
    private void RefreshCalcGearChoices()
    {
        var was = _loadingCalc;
        _loadingCalc = true;
        var wanted = CalcGearSet?.Id ?? (int.TryParse(_gearSets.GetSetting("calc_gear_set"), out var id) ? id : SelectedGearSet?.Id ?? 0);
        CalcGearChoices.Clear();
        CalcGearChoices.Add(NoGear);
        foreach (var set in GearSets) CalcGearChoices.Add(set);
        CalcGearSet = CalcGearChoices.FirstOrDefault(s => s.Id == wanted) ?? NoGear;
        _loadingCalc = was;
        SyncSimCompareSlots();
        // The addon just updated the set the calculator uses (a level up): follow it.
        if (!was && _characterLoaded && FollowGameCharacter(CalcGearSet)) RefreshCalcTalentSets();
    }

    private void BuffsChanged()
    {
        if (_loadingCalc) return;
        _gearSets.SetSetting("calc_buffs", string.Join(',', BuffToggles.Where(b => b.IsOn).Select(b => b.Buff.Key)));
        Recalculate();
    }

    private string CalcTalentKey(int classId) => "calc_talent_set:" + classId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Lists the talent sets of the calculator's class and picks the remembered (or active) one.</summary>
    private void RefreshCalcTalentSets()
    {
        if (CalcClass is not { } cls) return;
        var sets = _talentBuilds.List(cls.Id);
        if (sets.SequenceEqual(CalcTalentSets) && SelectedCalcTalentSet?.ClassId == cls.Id)
        {
            Recalculate();
            return;
        }

        _loadingCalcTalents = true;
        CalcTalentSets.Clear();
        foreach (var s in sets) CalcTalentSets.Add(s);
        var remembered = int.TryParse(_gearSets.GetSetting(CalcTalentKey(cls.Id)), out var id) ? id : _talentBuilds.EnsureActive(cls.Id);
        SelectedCalcTalentSet = CalcTalentSets.FirstOrDefault(s => s.Id == remembered) ?? CalcTalentSets.FirstOrDefault();
        _loadingCalcTalents = false;
        Recalculate();
    }

    partial void OnSelectedCalcTalentSetChanged(TalentSetInfo? value)
    {
        if (_loadingCalcTalents || value is null) return;
        _gearSets.SetSetting(CalcTalentKey(value.ClassId), value.Id.ToString(CultureInfo.InvariantCulture));
        Recalculate();
    }

    /// <summary>Talent spells of a talent set, plus a "points per tree" summary.</summary>
    private (List<TalentSpell> Spells, string Points) TalentSpellsFor(int classId, TalentSetInfo? set)
    {
        if (_talentService is null) return ([], "");
        var build = set is not null && set.ClassId == classId ? _talentBuilds.Load(set.Id) : _talentBuilds.LoadActive(classId);
        var (spells, points, cast) = TalentSpellsFromRanks(classId, build.Ranks);
        _castTalents = cast;
        return (spells, points);
    }

    /// <summary>
    /// Talent ranks (talent id → rank) as calculator talent spells, the points per tree ("31/20/0"), and the talents
    /// you cast yourself (their points count, their effect doesn't).
    /// </summary>
    private (List<TalentSpell> Spells, string Points, List<string> Cast) TalentSpellsFromRanks(int classId, IReadOnlyDictionary<int, int> ranks)
    {
        var spells = new List<TalentSpell>();
        var picked = new List<string>();
        if (_talentService is null) return (spells, "", []);
        foreach (var tree in _talentService.GetTrees(classId))
        {
            var points = 0;
            foreach (var talent in tree.Talents)
            {
                var rank = Math.Min(ranks.GetValueOrDefault(talent.Id), talent.MaxRank);
                if (rank <= 0) continue;
                points += rank;
                // Trait talents use one spell for every rank (scaled); classic ones have a spell per rank.
                var sameSpell = talent.RankSpells.Distinct().Count() == 1;
                spells.Add(sameSpell
                    ? new TalentSpell(talent.RankSpells[0], rank, $"{talent.Name} {rank}/{talent.MaxRank}")
                    {
                        Points = _talentService.RankPoints(talent.RankSpells[0], rank), // curve values (Improved Seals 5/10/15%)
                    }
                    : new TalentSpell(talent.RankSpells[rank - 1], 1, $"{talent.Name} {rank}/{talent.MaxRank}"));
            }
            picked.Add(points.ToString(CultureInfo.InvariantCulture));
        }

        // Talents you cast (Divine Favor: "your next heal crits") aren't always on: their points count, their
        // effect doesn't.
        var cast = new List<string>();
        if (_calcData is not null)
        {
            var active = _calcData.ActiveSpells(spells.Select(s => s.SpellId).ToList());
            var auras = _calcData.GetEffects(active.ToList());
            // Only the ones that would have changed a number (Divine Favor), not new spells (Holy Shock).
            cast = spells.Where(s => auras.TryGetValue(s.SpellId, out var e) && e.Any(x => x.Effect == 6))
                .Select(s => s.Source).ToList();
            spells.RemoveAll(s => active.Contains(s.SpellId));
        }
        return (spells, string.Join("/", picked), cast);
    }

    private static double? ParseStat(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// The character sheet. Naked stats: what you typed wins; blanks come from base stats recorded in game (the
    /// addon, per class, race and level), and only then from the estimate.
    /// </summary>
    private CharacterSheet SheetFor(int classId, int raceId, double?[] naked, IReadOnlyList<GearItem>? gear = null,
        IReadOnlyList<TalentSpell>? talents = null, IReadOnlyDictionary<int, List<EffectRow>>? effects = null,
        IEnumerable<Buff>? extra = null, IReadOnlyList<Buff>? buffs = null)
    {
        BaseStatsLookup? fromGame = null;
        if (naked.Any(v => v is null))
        {
            try { fromGame = _baseStats.Find(classId, raceId, CalcLevel); }
            catch (Exception) { } // no recorded stats: the estimate is used
        }
        var filled = fromGame is null
            ? naked
            : Enumerable.Range(0, 5).Select(i => i < naked.Length && naked[i] is { } v ? v : (double?)fromGame.Stats[i]).ToArray();
        var sheet = StatEngine.Compute(new CharacterInput
        {
            ClassId = classId,
            RaceId = raceId,
            Level = CalcLevel,
            NakedStats = filled,
            Gear = gear ?? _calcGear,
            Talents = talents ?? _talentSpells,
            Buffs = (buffs ?? BuffToggles.Where(b => b.IsOn).Select(b => b.Buff).ToList()).Concat(extra ?? []).ToList(),
            Effects = effects ?? _effects,
        });
        if (fromGame is not null) sheet.Notes.Add($"Naked stats {fromGame.Source}.");
        return sheet;
    }

    /// <summary>Every class/race/level base stat row recorded in game, as CSV on the clipboard (to share or check).</summary>
    [RelayCommand]
    private void CopyBaseStats()
    {
        try
        {
            var rows = _baseStats.All();
            if (rows.Count == 0)
            {
                Toast("No base stats recorded yet. Log in characters with the addon (each level is saved by itself).");
                return;
            }
            string ClassName(int id) => TalentClasses.FirstOrDefault(c => c.Id == id)?.Name ?? $"class {id}";
            string RaceName(int id) => Races.FirstOrDefault(r => r.Id == id)?.Name ?? $"race {id}";
            Clipboard.SetText(_baseStats.Csv(ClassName, RaceName));
            Toast($"Copied {rows.Count} base stat rows (CSV).");
        }
        catch (Exception ex)
        {
            Toast($"Couldn't copy the base stats: {ex.Message}");
        }
    }

    /// <summary>Rebuilds the character sheet and the damage numbers from everything above.</summary>
    private void Recalculate()
    {
        if (_loadingCalc || _loadingGear || _calcData is null) return;
        if (!_characterLoaded)
        {
            if (TalentClasses.Count == 0) return;
            LoadCharacter();
            return; // LoadCharacter ends by recalculating
        }

        SheetLines.Clear();
        GearTotals.Clear();
        CalcNotes.Clear();
        if (CalcClass is not { } cls || CalcRace is not { } race)
        {
            CalcHeader = "Pick a class and race.";
            return;
        }

        var gearSet = CalcGearSet is { Id: > 0 } g ? g : null;
        CalcHeader = $"{race.Name} {cls.Name}, level {CalcLevel}" + (gearSet is null ? ", no gear" : $", wearing {gearSet.Name}");
        if (!CharacterBase.CanBe(cls.Id, race.Id)) CalcHeader += " (not a Classic combination)";

        string points;
        (_talentSpells, points) = TalentSpellsFor(cls.Id, SelectedCalcTalentSet);
        _baseTalentSpells = _talentSpells;
        CalcTalentLine = _talentSpells.Count > 0
            ? $"Talents {points} ({SelectedCalcTalentSet?.Name ?? "active set"})"
            : "No talents picked in this talent set (Talents page)";

        var bySlot = gearSet is null ? new Dictionary<int, GearItem>() : SetGearBySlot(gearSet.Id);
        _calcGear = bySlot.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        _calcMainHand = bySlot.GetValueOrDefault(GearSlots.MainHand);
        _calcOffHand = bySlot.GetValueOrDefault(GearSlots.OffHand);
        // Set bonuses count like talents: stats on the sheet, spell modifiers in the spell math.
        var setBonuses = _calcData.GetSetBonuses(_calcGear.Select(i => i.Id).ToList());
        _talentSpells = _talentSpells.Concat(setBonuses.Select(b => b.AsTalent())).ToList();
        _calcRanged = bySlot.GetValueOrDefault(18);
        var spellIds = _calcGear.SelectMany(x => x.EquipSpells.Concat(x.OnHitSpells)).Concat(_talentSpells.Select(t => t.SpellId)).ToList();
        _effects = _calcData.GetEffects(spellIds);

        _sheet = SheetFor(cls.Id, race.Id, [ParseStat(NakedStr), ParseStat(NakedAgi), ParseStat(NakedSta), ParseStat(NakedInt), ParseStat(NakedSpi)]);
        foreach (var row in SheetRow.FromLines(_sheet.Lines())) SheetLines.Add(row);

        // Weapons: white damage and on-hit procs.
        var weapons = new List<WeaponEngine.WeaponSlot>();
        foreach (var (slot, label, offHand, ranged) in new[]
                 {
                     (GearSlots.MainHand, "Main hand", false, false),
                     (GearSlots.OffHand, "Off hand", true, false),
                     (18, "Ranged", false, true),
                 })
        {
            if (bySlot.TryGetValue(slot, out var item) && item.IsWeapon)
                weapons.Add(new WeaponEngine.WeaponSlot(label, item, offHand, ranged));
        }
        var procs = BuffToggles.Where(b => b.IsOn && b.Buff.OnHit is not null).Select(b => b.Buff.OnHit!).ToList();
        WeaponLines.Clear();
        foreach (var row in SheetRow.FromLines(WeaponEngine.Compute(weapons, _sheet, _effects, procs, TargetLevelDiff)))
            WeaponLines.Add(row);
        // Paladin seals: holy damage on your hits.
        var sealLines = SealEngine.Seals(_calcData, cls.Id, CalcLevel, _sheet, _talentSpells, _calcMainHand, TargetLevelDiff, KnownSpellIds(cls.Id))
            .Select(s => new StatLine("Seals: holy damage on your hits", $"{s.Name}{(s.Rank.Length > 0 ? $" ({s.Rank})" : "")}",
                $"{Math.Round(s.PerProc):0} a hit, {s.How}: {s.PerSecond.ToString("0.0", CultureInfo.InvariantCulture)} DPS"))
            .ToList();
        foreach (var row in SheetRow.FromLines(sealLines)) WeaponLines.Add(row);
        HasWeapons = WeaponLines.Count > 0;
        foreach (var note in _sheet.Notes) CalcNotes.Add(note);
        if (_castTalents.Count > 0)
            CalcNotes.Add($"Not counted, you cast them: {string.Join(", ", _castTalents)}.");
        foreach (var note in SetBonusNotes(setBonuses, _effects)) CalcNotes.Add(note);
        if (gearSet is not null && GameSheetNote(gearSet, cls.Id) is { } inGame) CalcNotes.Add(inGame);

        // Gear page: what the selected gear set alone adds.
        RefreshGearTotals();

        if (_spellListFor != (cls.Id, CalcLevel))
        {
            _spellListFor = (cls.Id, CalcLevel);
            _allCalcSpells = _calcData.GetCalcSpells(cls.Id, CalcLevel).ToList();
            FilterCalcSpells();
        }
        ComputeDamage();
        RunSim();
    }

    /// <summary>
    /// Your character sheet from the game (saved with a gear set the addon synced) next to the calculator's numbers,
    /// when the calculator is set to that character's class and level. Null otherwise.
    /// </summary>
    private string? GameSheetNote(GearSetInfo set, int classId)
    {
        if (_sheet is null || set.ClassId != classId || set.Level != CalcLevel) return null;
        var stats = (_gearSets.GetSetting($"gamesheet:{set.Id}") ?? "").Split(';')
            .Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        if (stats.Count == 0) return null;
        var inv = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        void Compare(string key, string label, double here, string unit)
        {
            if (stats.TryGetValue(key, out var text) && double.TryParse(text, NumberStyles.Float, inv, out var game))
                parts.Add($"{label} {game.ToString("0.##", inv)}{unit} (here {here.ToString("0.##", inv)}{unit})");
        }
        Compare("crit", "melee crit", _sheet.MeleeCrit, "%");
        Compare("scrit", "spell crit", _sheet.SpellCrit, "%");
        return parts.Count == 0 ? null : $"In game, level {set.Level}: {string.Join(", ", parts)}.";
    }

    /// <summary>
    /// What your set bonuses do in the calculator: counted (stats, spell modifiers), or not yet (procs, triggered
    /// damage and the like).
    /// </summary>
    private static IEnumerable<string> SetBonusNotes(IReadOnlyList<ActiveSetBonus> bonuses, IReadOnlyDictionary<int, List<EffectRow>> effects)
    {
        if (bonuses.Count == 0) yield break;
        string Short(ActiveSetBonus b) => $"{b.SetName} ({b.Threshold}): {b.Text.Trim()}";
        // Counted: stat auras and spell modifiers the stat and spell math read; the rest (procs, triggers) isn't yet.
        bool Counted(ActiveSetBonus b) => (effects.GetValueOrDefault(b.SpellId) ?? []).Any(e => e.Effect == 6 && e.Aura is not (4 or 42 or 109 or 23));
        var counted = bonuses.Where(Counted).ToList();
        var not = bonuses.Where(b => !Counted(b)).ToList();
        if (counted.Count > 0) yield return "Set bonuses counted: " + string.Join("; ", counted.Select(Short));
        if (not.Count > 0) yield return "Set bonuses not counted yet (procs and triggered effects): " + string.Join("; ", not.Select(Short));
    }

    /// <summary>Gear page totals: the Gear page's selected set on its own (no character).</summary>
    private void RefreshGearTotals()
    {
        GearTotals.Clear();
        if (_calcData is null || SelectedGearSet is not { } set) return;
        var items = SetGear(set.Id);
        var effects = _calcData.GetEffects(items.SelectMany(i => i.EquipSpells).ToList());
        var bag = StatEngine.Compute(new CharacterInput { ClassId = 1, RaceId = 1, Gear = items, Effects = effects }).GearOnly;
        foreach (var (stat, value) in bag.NonZero.OrderBy(v => v.Key))
            GearTotals.Add(new SheetRow(Humanize(stat), "+" + Math.Round(value).ToString("0", CultureInfo.InvariantCulture), false));
    }

    /// <summary>The selected spell for every race this class can be (Classic combinations), same gear and talents.</summary>
    private void CompareRaces(CalcSpell spell, IReadOnlyDictionary<int, List<EffectRow>> effects)
    {
        RaceRows.Clear();
        if (CalcClass is not { } cls) return;
        var inv = CultureInfo.InvariantCulture;
        foreach (var race in Races.Where(r => CharacterBase.CanBe(cls.Id, r.Id)))
        {
            // Each race uses its own saved naked stats when you entered them, otherwise the estimate.
            var parts = (_gearSets.GetSetting($"naked:{cls.Id}:{race.Id}") ?? "").Split(',');
            var naked = Enumerable.Range(0, 5).Select(i => i < parts.Length ? ParseStat(parts[i]) : null).ToArray();
            var sheet = SheetFor(cls.Id, race.Id, naked);
            var result = DamageEngine.Compute(spell, effects, sheet, _talentSpells, TargetLevelDiff, _calcMainHand, _calcRanged);
            var physical = StatBag.Schools(spell.SchoolMask).All(s => s == 0);
            // Heals compare healing per cast and per second; everything else damage.
            var heal = result.IsHeal;
            RaceRows.Add(new RaceCompareRow(
                race.Name,
                Math.Round(heal ? result.HealPerCast : result.ExpectedPerCast).ToString("0", inv),
                (heal ? result.Hps : result.Dps).ToString("0.0", inv),
                (physical && !heal ? sheet.MeleeCrit : sheet.SpellCrit).ToString("0.00", inv) + "%",
                race.Id == CalcRace?.Id));
        }
        HasRaceRows = RaceRows.Count > 1;
    }

    // ----- Saved calculations -----

    private void LoadSnapshots(int? select = null)
    {
        Snapshots.Clear();
        foreach (var s in _snapshots.List()) Snapshots.Add(s);
        SelectedSnapshot = Snapshots.FirstOrDefault(s => s.Id == select);
    }

    /// <summary>Everything shown right now, as "Group / Label: value" lines.</summary>
    private List<string> CurrentOutput()
    {
        var lines = new List<string> { CalcHeader, CalcTalentLine, SelectedSpellTitle };
        string? group = null;
        foreach (var row in SheetLines.Concat(WeaponLines).Concat(DamageLines))
        {
            if (row.IsHeader) { group = row.Label; continue; }
            lines.Add($"{group} / {row.Label}: {row.Value}");
        }
        lines.AddRange(DamageModifiers);
        if (SpellRows.Count > 0)
        {
            lines.Add(SpellCompareTitle + " (per cast / per sec / per mana / +100 power):");
            lines.AddRange(SpellRows.Select(r => $"  {r.Name}: {r.PerCast} / {r.PerSec} / {r.PerCost} / {r.Per100Power}"));
        }
        return lines;
    }

    [RelayCommand]
    private void SaveSnapshot()
    {
        if (CalcClass is null || CalcRace is null) return;
        var spell = _allCalcSpells.FirstOrDefault(s => s.Id == (SelectedCalcRank ?? SelectedCalcSpell)?.Id);
        var name = SnapshotName.Trim().Length > 0
            ? SnapshotName.Trim()
            : $"{CalcRace.Name} {CalcClass.Name} - {spell?.Name ?? "no spell"} {spell?.Rank}".Trim();
        var id = _snapshots.Save(new CalcSnapshot
        {
            Name = name,
            SavedUtc = DateTime.UtcNow,
            ClassId = CalcClass.Id,
            RaceId = CalcRace.Id,
            Level = CalcLevel,
            GearSetId = CalcGearSet?.Id ?? 0,
            GearSetName = CalcGearSet?.Name ?? "",
            TalentSetId = SelectedCalcTalentSet?.Id ?? 0,
            TalentSetName = SelectedCalcTalentSet?.Name ?? "",
            SpellId = spell?.Id ?? 0,
            SpellName = spell?.Name ?? "",
            TargetLevelDiff = TargetLevelDiff,
            Buffs = BuffToggles.Where(b => b.IsOn).Select(b => b.Buff.Key).ToList(),
            NakedStats = [NakedStr, NakedAgi, NakedSta, NakedInt, NakedSpi],
            Output = CurrentOutput(),
        });
        SnapshotName = "";
        LoadSnapshots(id);
        Toast($"Saved calculation \"{name}\".");
    }

    [RelayCommand]
    private void LoadSnapshot()
    {
        if (SelectedSnapshot is null || _snapshots.Load(SelectedSnapshot.Id) is not { } snap) return;

        _loadingCalc = true;
        if (snap.ClassId > 0) CalcClass = TalentClasses.FirstOrDefault(c => c.Id == snap.ClassId) ?? CalcClass;
        if (snap.RaceId > 0) CalcRace = Races.FirstOrDefault(r => r.Id == snap.RaceId) ?? CalcRace;
        CalcLevel = snap.Level > 0 ? snap.Level : 60;
        CalcGearSet = CalcGearChoices.FirstOrDefault(g => g.Id == snap.GearSetId) ?? NoGear;
        TargetLevelDiff = snap.TargetLevelDiff;
        if (snap.NakedStats.Count == 5)
            (NakedStr, NakedAgi, NakedSta, NakedInt, NakedSpi) = (snap.NakedStats[0], snap.NakedStats[1], snap.NakedStats[2], snap.NakedStats[3], snap.NakedStats[4]);
        foreach (var toggle in BuffToggles) toggle.IsOn = snap.Buffs.Contains(toggle.Buff.Key);
        _loadingCalc = false;

        // Persist the restored state, then pick the talent set and spell.
        _gearSets.SetSetting(NakedKey(), NakedText());
        _gearSets.SetSetting("calc_buffs", string.Join(',', snap.Buffs));
        _gearSets.SetSetting("calc_gear_set", (CalcGearSet?.Id ?? 0).ToString(CultureInfo.InvariantCulture));
        _gearSets.SetSetting("calc_character", string.Join(',', CalcClass?.Id ?? 0, CalcRace?.Id ?? 0, CalcLevel));
        if (snap.GearSetId > 0 && CalcGearSet?.Id != snap.GearSetId)
            Toast($"The gear set \"{snap.GearSetName}\" no longer exists; loaded without gear.");

        CalcTalentSets.Clear(); // force a refresh for the restored class
        RefreshCalcTalentSets();
        if (CalcTalentSets.FirstOrDefault(t => t.Id == snap.TalentSetId) is { } talents) SelectedCalcTalentSet = talents;
        Recalculate();

        CalcFilter = "";
        if (CalcSpells.FirstOrDefault(s => s.Name == snap.SpellName) is { } row)
        {
            SelectedCalcSpell = row;
            SelectedCalcRank = CalcRanks.FirstOrDefault(r => r.Id == snap.SpellId) ?? CalcRanks.FirstOrDefault();
        }

        // Compare: the headline numbers then vs now.
        var now = CurrentOutput();
        var changed = snap.Output.Where(line => line.Contains("Expected per cast") || line.Contains("DPS"))
            .Select(line => (Then: line, Now: now.FirstOrDefault(n => n.Split(':')[0] == line.Split(':')[0]) ?? "(gone)"))
            .Where(p => p.Then != p.Now)
            .Select(p => $"{p.Then.Split(':')[0]}: was{p.Then[(p.Then.IndexOf(':') + 1)..]}, now{(p.Now.Contains(':') ? p.Now[(p.Now.IndexOf(':') + 1)..] : " " + p.Now)}")
            .ToList();
        SnapshotCompare = changed.Count == 0
            ? $"Loaded \"{snap.Name}\". Same results as when it was saved."
            : $"Loaded \"{snap.Name}\". Changed since saving (gear or talents edited):\n" + string.Join("\n", changed);
    }

    [RelayCommand]
    private void DeleteSnapshot()
    {
        if (SelectedSnapshot is null) return;
        _snapshots.Delete(SelectedSnapshot.Id);
        LoadSnapshots();
        SnapshotCompare = "";
    }

    [RelayCommand]
    private void CopyCalcResult()
    {
        try
        {
            var lines = CurrentOutput();
            if (RaceRows.Count > 1)
            {
                lines.Add("Race comparison:");
                lines.AddRange(RaceRows.Select(r => $"{r.Race}: {r.PerCast} per cast, {r.Dps} DPS, crit {r.Crit}"));
            }
            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            Toast("Calculation copied.");
        }
        catch (Exception)
        {
            Toast("Couldn't reach the clipboard.");
        }
    }

    private void FilterCalcSpells()
    {
        var keep = SelectedCalcSpell?.Id;
        var filter = CalcFilter.Trim();
        CalcSpells.Clear();
        var shown = new HashSet<string>();
        foreach (var s in _allCalcSpells.Where(x => filter.Length == 0 || x.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            if (!shown.Add(s.Name)) continue; // one row per spell; ranks are picked next to the results
            var kind = s.Heals && s.Damages ? "damage + heal" : s.Heals ? "heal" : "";
            var meta = string.Join(" · ", new[] { s.Rank, ItemText.SchoolMask(s.SchoolMask), kind }.Where(x => x.Length > 0));
            CalcSpells.Add(new SpellRow(s.Id, s.Name, meta, s.IconId));
        }
        SelectedCalcSpell = CalcSpells.FirstOrDefault(r => r.Id == keep);
        if (SelectedCalcSpell is null) CalcRanks.Clear();
    }

    private void ComputeDamage()
    {
        DamageLines.Clear();
        DamageModifiers.Clear();
        if (_calcData is null || _sheet is null || SelectedCalcSpell is not { } row)
        {
            SelectedSpellTitle = "Pick a spell";
            RaceRows.Clear();
            HasRaceRows = false;
            return;
        }
        var spell = _allCalcSpells.FirstOrDefault(s => s.Id == (SelectedCalcRank ?? row).Id);
        if (spell is null) return;

        SelectedSpellTitle = spell.Rank.Length > 0 ? $"{spell.Name} ({spell.Rank})" : spell.Name;
        var needed = new List<int> { spell.Id };
        needed.AddRange(_talentSpells.Select(t => t.SpellId));
        var effects = _calcData.GetEffects(needed);

        var result = DamageEngine.Compute(spell, effects, _sheet, _talentSpells, TargetLevelDiff, _calcMainHand, _calcRanged);
        foreach (var line in SheetRow.FromLines(result.Lines)) DamageLines.Add(line);
        foreach (var modifier in result.Modifiers) DamageModifiers.Add(modifier);
        foreach (var note in result.Notes) DamageModifiers.Add(note);
        CompareRaces(spell, effects);
        CompareSpells(spell);
    }

    /// <summary>
    /// Every damage spell (or every heal, when a heal is picked) at its best rank, or every rank of the picked spell:
    /// what it does per cast, per second and per point of cost, and how much 100 more power adds per cast, so it shows
    /// which spells scale best with spell power, healing power or attack power. Same gear, talents, buffs and target.
    /// </summary>
    private void CompareSpells(CalcSpell current)
    {
        SpellRows.Clear();
        HasSpellRows = false;
        if (_calcData is null || _sheet is null || CalcClass is not { } cls || CalcRace is not { } race) return;
        var heal = current.Heals && !current.Damages;
        var spells = CompareRanks
            ? _allCalcSpells.Where(s => s.Name == current.Name).ToList()
            : _allCalcSpells.Where(s => heal ? s.Heals : s.Damages).GroupBy(s => s.Name).Select(g => g.First()).ToList();
        if (spells.Count < 2) return;

        var effects = _calcData.GetEffects(spells.Select(s => s.Id).Concat(_talentSpells.Select(t => t.SpellId)).ToList());
        // The same character with 100 more of every kind of power, to see how each spell scales.
        var probe = new Buff("probe", "+100 power", "", [(Stat.SpellPower, 100), (Stat.Healing, 100), (Stat.AttackPower, 100), (Stat.RangedAttackPower, 100)]);
        var naked = new[] { ParseStat(NakedStr), ParseStat(NakedAgi), ParseStat(NakedSta), ParseStat(NakedInt), ParseStat(NakedSpi) };
        var boosted = StatEngine.Compute(new CharacterInput
        {
            ClassId = cls.Id,
            RaceId = race.Id,
            Level = CalcLevel,
            NakedStats = naked,
            Gear = _calcGear,
            Talents = _talentSpells,
            Buffs = BuffToggles.Where(b => b.IsOn).Select(b => b.Buff).Append(probe).ToList(),
            Effects = _effects,
        });

        var inv = CultureInfo.InvariantCulture;
        var rows = new List<(SpellCompareRow Row, double PerSec)>();
        foreach (var s in spells)
        {
            var now = DamageEngine.Compute(s, effects, _sheet, _talentSpells, TargetLevelDiff, _calcMainHand, _calcRanged);
            var more = DamageEngine.Compute(s, effects, boosted, _talentSpells, TargetLevelDiff, _calcMainHand, _calcRanged);
            var perCast = heal ? now.HealPerCast : now.ExpectedPerCast;
            if (perCast <= 0) continue;
            var perSec = heal ? now.Hps : now.Dps;
            var gain = (heal ? more.HealPerCast : more.ExpectedPerCast) - perCast;
            var name = CompareRanks || s.Rank.Length == 0 ? (s.Rank.Length > 0 ? s.Rank : s.Name) : $"{s.Name} ({s.Rank})";
            rows.Add((new SpellCompareRow(
                name,
                Math.Round(perCast).ToString("0", inv),
                perSec.ToString("0.0", inv),
                now.Cost > 0 ? (perCast / now.Cost).ToString("0.00", inv) : "free",
                gain > 0.5 ? "+" + Math.Round(gain).ToString("0", inv) : "—",
                s.Id == current.Id), perSec));
        }
        foreach (var (row, _) in CompareRanks ? rows : rows.OrderByDescending(r => r.PerSec).ToList()) SpellRows.Add(row);
        SpellCompareTitle = CompareRanks ? $"Ranks of {current.Name}" : heal ? "Your heals" : "Your damage spells";
        HasSpellRows = SpellRows.Count > 1;
    }

    /// <summary>"SpellCritPct" -> "Spell crit %".</summary>
    private static string Humanize(Stat stat)
    {
        var text = stat.ToString().Replace("Pct", " %");
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (i > 0 && char.IsUpper(text[i]) && text[i - 1] != ' ') builder.Append(' ');
            builder.Append(builder.Length == 0 ? text[i] : char.ToLowerInvariant(text[i]));
        }
        return builder.ToString();
    }
}
