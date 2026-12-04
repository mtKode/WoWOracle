using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WowCompanion.Core;
using WowCompanion.Core.Calc;

namespace WowCompanion.Desktop;

/// <summary>A row of the gear set comparison: a label and one value per compared set (up to three).</summary>
public sealed record SimCompareRow(string Label, string A, string B, string C, string Tip = "", bool IsHeader = false);

/// <summary>One gear set picked for the sim's comparison.</summary>
public sealed partial class SimCompareSlot(GearSetInfo set, Action changed, Action<SimCompareSlot> remove) : ObservableObject
{
    private GearSetInfo _set = set;

    /// <summary>The picked set. Null from the list (it's being refilled) is ignored: the slot keeps its set.</summary>
    public GearSetInfo? Set
    {
        get => _set;
        set
        {
            if (value is null || value == _set) return;
            _set = value;
            OnPropertyChanged();
            changed();
        }
    }

    /// <summary>Points the slot at the refilled list's copy of its set, without rerunning anything.</summary>
    public void Resync(GearSetInfo fresh)
    {
        _set = fresh;
        OnPropertyChanged(nameof(Set));
    }

    [RelayCommand]
    private void Remove() => remove(this);
}

/// <summary>
/// Calculator page, Sim: up to three saved gear sets side by side, each simmed with the calculator's class, race,
/// level, talents and buffs (and its own set bonuses). Below them, what one more point of each stat adds per
/// second with each set: the stat weights.
/// </summary>
public partial class MainViewModel
{
    private const int SimCompareMax = 3;
    private const string SimCompareSetting = "sim_compare";

    public ObservableCollection<SimCompareSlot> SimCompareSlots { get; } = [];
    public ObservableCollection<SimCompareRow> SimCompareRows { get; } = [];
    public bool CanAddSimCompare => SimCompareSlots.Count < SimCompareMax && GearSets.Count > SimCompareSlots.Count;
    public bool HasSimCompare => SimCompareSlots.Count > 0;
    public bool NoSimCompare => !HasSimCompare;
    private bool _simCompareLoaded;

    /// <summary>A character to sim: the sheet, its talents (set bonuses in) and weapons.</summary>
    private sealed record SimCharacter(CharacterSheet Sheet, List<TalentSpell> Talents, GearItem? MainHand, GearItem? OffHand, GearItem? Ranged);

    /// <summary>What a comparison needs, read on the UI thread before it runs in the background.</summary>
    private sealed record SimCompareJob(int ClassId, int RaceId, List<GearSetInfo> Sets, double?[] Naked, List<Buff> Buffs,
        List<TalentSpell> Talents, List<SimProbe> Probes);

    private int _simCompareVersion;

    /// <summary>A stat added to see what it's worth: Size points of it (1 for a percent).</summary>
    private sealed record SimProbe(string Label, double Size, string Unit, (Stat Stat, double Amount)[] Effects);

    [RelayCommand]
    private void AddSimCompare()
    {
        if (!CanAddSimCompare) return;
        var used = SimCompareSlots.Select(s => s.Set?.Id).ToHashSet();
        // The calculator's gear first, then sets of the calculator's class, then any.
        var pick = (CalcGearSet is { Id: > 0 } now && !used.Contains(now.Id) ? GearSets.FirstOrDefault(g => g.Id == now.Id) : null)
                   ?? GearSets.FirstOrDefault(g => !used.Contains(g.Id) && g.ClassId == CalcClass?.Id)
                   ?? GearSets.FirstOrDefault(g => !used.Contains(g.Id));
        if (pick is null) return;
        SimCompareSlots.Add(NewSimCompareSlot(pick));
        SimCompareChanged();
    }

    private SimCompareSlot NewSimCompareSlot(GearSetInfo set) => new(set, SimCompareChanged, slot =>
    {
        SimCompareSlots.Remove(slot);
        SimCompareChanged();
    });

    private void SimCompareChanged()
    {
        _gearSets.SetSetting(SimCompareSetting, string.Join(",", SimCompareSlots.Select(s => s.Set?.Id ?? 0)));
        OnPropertyChanged(nameof(CanAddSimCompare));
        OnPropertyChanged(nameof(HasSimCompare));
        OnPropertyChanged(nameof(NoSimCompare));
        RunSimCompare();
    }

    /// <summary>After the gear set list is reloaded: slots follow their set's new copy; deleted sets drop out.</summary>
    private void SyncSimCompareSlots()
    {
        if (!_simCompareLoaded)
        {
            if (GearSets.Count == 0) return;
            _simCompareLoaded = true;
            foreach (var part in (_gearSets.GetSetting(SimCompareSetting) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (SimCompareSlots.Count >= SimCompareMax) break;
                if (int.TryParse(part, out var id) && GearSets.FirstOrDefault(g => g.Id == id) is { } set)
                    SimCompareSlots.Add(NewSimCompareSlot(set));
            }
        }
        foreach (var slot in SimCompareSlots.ToList())
        {
            if (GearSets.FirstOrDefault(g => g.Id == slot.Set?.Id) is { } fresh) slot.Resync(fresh);
            else SimCompareSlots.Remove(slot);
        }
        OnPropertyChanged(nameof(CanAddSimCompare));
        OnPropertyChanged(nameof(HasSimCompare));
        OnPropertyChanged(nameof(NoSimCompare));
    }

    /// <summary>The calculator's character wearing a gear set, plus extra stats (a probe), set bonuses in.</summary>
    private SimCharacter SimCharacterWith(SimCompareJob job, Dictionary<int, GearItem> bySlot, IReadOnlyList<Buff> extra)
    {
        var gear = bySlot.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        var bonuses = _calcData!.GetSetBonuses(gear.Select(i => i.Id).ToList());
        var talents = job.Talents.Concat(bonuses.Select(b => b.AsTalent())).ToList();
        var effects = _calcData.GetEffects(gear.SelectMany(x => x.EquipSpells.Concat(x.OnHitSpells))
            .Concat(talents.Select(t => t.SpellId)).ToList());
        var sheet = SheetFor(job.ClassId, job.RaceId, job.Naked, gear, talents, effects, extra, job.Buffs);
        return new SimCharacter(sheet, talents, bySlot.GetValueOrDefault(GearSlots.MainHand),
            bySlot.GetValueOrDefault(GearSlots.OffHand), bySlot.GetValueOrDefault(18));
    }

    /// <summary>Per second over each length, with the sim's spell choices and spellbook.</summary>
    private double[] SimPerSecond(int classId, SimCharacter c, double[] lengths, HashSet<string> off, HashSet<string> on, List<int>? known)
    {
        var (spells, _) = SimEngine.Build(_calcData!, classId, CalcLevel, c.Sheet, c.Talents, TargetLevelDiff,
            c.MainHand, c.Ranged, SimHealing, off, on, known);
        var white = SimWhite(classId, c.Sheet, c.MainHand, c.OffHand, c.Ranged).PerSecond;
        var mp5 = c.Sheet.Totals[Stat.Mp5];
        return lengths.Select(t => SimEngine.Run(spells, white, t, c.Sheet.Mana, mp5, SimLimitMana).PerSecond).ToArray();
    }

    /// <summary>Stats to weigh: what the sim can use for damage, or for healing.</summary>
    private List<SimProbe> SimProbes()
    {
        if (SimHealing)
        {
            var heal = new List<SimProbe>
            {
                new("Healing", 10, "", [(Stat.Healing, 10)]),
                new("Intellect", 10, "", [(Stat.Intellect, 10)]),
                new("Spell crit", 1, "%", [(Stat.SpellCritPct, 1)]),
            };
            if (SimLimitMana)
            {
                heal.Add(new SimProbe("Spirit", 10, "", [(Stat.Spirit, 10)]));
                heal.Add(new SimProbe("Mana per 5", 5, "", [(Stat.Mp5, 5)]));
            }
            return heal;
        }
        return
        [
            new("Strength", 10, "", [(Stat.Strength, 10)]),
            new("Agility", 10, "", [(Stat.Agility, 10)]),
            new("Intellect", 10, "", [(Stat.Intellect, 10)]),
            new("Attack power", 20, "", [(Stat.AttackPower, 20)]),
            new("Spell damage", 10, "", [(Stat.SpellPower, 10)]),
            new("Crit (melee and spell)", 1, "%", [(Stat.MeleeCritPct, 1), (Stat.SpellCritPct, 1)]),
            new("Hit (melee and spell)", 1, "%", [(Stat.MeleeHitPct, 1), (Stat.SpellHitPct, 1)]),
        ];
    }

    /// <summary>Runs the comparison in the background (a second or so); a newer run replaces an older one's rows.</summary>
    private async void RunSimCompare()
    {
        var version = ++_simCompareVersion;
        if (!ShowCalcSim || SimCompareSlots.Count == 0 || _calcData is null || CalcClass is not { } cls || CalcRace is not { } race)
        {
            SimCompareRows.Clear();
            return;
        }
        // The last numbers stay up while the new ones are worked out.
        if (SimCompareRows.Count == 0) SimCompareRows.Add(new SimCompareRow("Simming…", "", "", ""));
        var job = new SimCompareJob(cls.Id, race.Id, SimCompareSlots.Select(s => s.Set!).ToList(),
            [ParseStat(NakedStr), ParseStat(NakedAgi), ParseStat(NakedSta), ParseStat(NakedInt), ParseStat(NakedSpi)],
            BuffToggles.Where(b => b.IsOn).Select(b => b.Buff).ToList(), _baseTalentSpells.ToList(), SimProbes());
        List<SimCompareRow> rows;
        try
        {
            rows = await Task.Run(() => SimCompareRowsFor(job));
        }
        catch (Exception ex)
        {
            rows = [new SimCompareRow("Couldn't compare: " + ex.Message, "", "", "")];
            Log("Sim gear compare failed: " + ex, "warn");
        }
        if (version != _simCompareVersion) return; // something changed meanwhile: a newer run is on its way
        SimCompareRows.Clear();
        foreach (var row in rows) SimCompareRows.Add(row);
    }

    private List<SimCompareRow> SimCompareRowsFor(SimCompareJob job)
    {
        var inv = CultureInfo.InvariantCulture;
        var classId = job.ClassId;
        var (off, on) = SimChoices(classId);
        var known = KnownSpellIds(classId);
        double[] lengths = [15, 60];
        var sets = job.Sets;
        var probes = job.Probes;
        var rows = new List<SimCompareRow>();

        var chars = new List<SimCharacter>();
        var results = new List<double[]>();
        var weights = new List<double[]>(); // per set: gain per point (1 min) for each probe
        foreach (var set in sets)
        {
            var bySlot = SetGearBySlot(set.Id);
            var c = SimCharacterWith(job, bySlot, []);
            var baseline = SimPerSecond(classId, c, lengths, off, on, known);
            chars.Add(c);
            results.Add(baseline);
            weights.Add(probes.Select(p =>
            {
                var probe = new Buff("probe", p.Label, "Probe", p.Effects);
                var more = SimPerSecond(classId, SimCharacterWith(job, bySlot, [probe]), [60], off, on, known)[0];
                return (more - baseline[1]) / p.Size;
            }).ToArray());
        }

        string Cell(int i, Func<int, string> f) => i < sets.Count ? f(i) : "";
        SimCompareRow Row(string label, Func<int, string> f, string tip = "") => new(label, Cell(0, f), Cell(1, f), Cell(2, f), tip);
        string N1(double v) => v.ToString("N1", inv);
        string N0(double v) => Math.Round(v).ToString("N0", inv);
        string Pct(double v) => v.ToString("0.##", inv) + "%";
        var what = SimHealing ? "Healing" : "Damage";

        rows.Add(new SimCompareRow("", Cell(0, i => sets[i].Name), Cell(1, i => sets[i].Name), Cell(2, i => sets[i].Name), IsHeader: true));
        rows.Add(Row($"{what} a second, 15 s", i => N1(results[i][0])));
        rows.Add(Row($"{what} a second, 1 min", i => N1(results[i][1])));
        if (sets.Count > 1)
            rows.Add(Row("Against the first", i => i == 0 || results[0][1] <= 0
                ? "—"
                : ((results[i][1] / results[0][1] - 1) * 100).ToString("+0.0;-0.0;0.0", inv) + "%",
                "1 minute, against the first set's"));

        // The stats that move the numbers, as the calculator's sheet shows them.
        var spellPower = chars.Select(c => Enumerable.Range(1, 6).Max(c.Sheet.SpellPowerFor)).ToList();
        rows.Add(new SimCompareRow("Stats", "", "", "", IsHeader: true));
        if (SimHealing)
        {
            rows.Add(Row("Healing", i => N0(chars[i].Sheet.HealingPower)));
            rows.Add(Row("Spell crit", i => Pct(chars[i].Sheet.SpellCrit)));
            rows.Add(Row("Intellect", i => N0(chars[i].Sheet.Intellect)));
            rows.Add(Row("Spirit", i => N0(chars[i].Sheet.Spirit)));
            rows.Add(Row("Mana", i => N0(chars[i].Sheet.Mana)));
            rows.Add(Row("Mana per 5", i => N0(chars[i].Sheet.Totals[Stat.Mp5])));
        }
        else
        {
            rows.Add(Row("Attack power", i => N0(chars[i].Sheet.AttackPower)));
            rows.Add(Row("Spell damage", i => N0(spellPower[i]), "The best school's"));
            rows.Add(Row("Melee crit / hit", i => $"{Pct(chars[i].Sheet.MeleeCrit)} / {Pct(chars[i].Sheet.MeleeHit)}"));
            rows.Add(Row("Spell crit / hit", i => $"{Pct(chars[i].Sheet.SpellCrit)} / {Pct(chars[i].Sheet.SpellHit)}"));
            rows.Add(Row("Strength / Agility", i => $"{N0(chars[i].Sheet.Strength)} / {N0(chars[i].Sheet.Agility)}"));
            rows.Add(Row("Intellect", i => N0(chars[i].Sheet.Intellect)));
            rows.Add(Row("Mana", i => N0(chars[i].Sheet.Mana)));
        }

        // Stat weights: a second's worth of each point, and how it ranks against the set's best stat.
        rows.Add(new SimCompareRow($"Worth of a point ({what.ToLowerInvariant()} a second, 1 min)", "", "", "", IsHeader: true));
        for (var p = 0; p < probes.Count; p++)
        {
            var probe = probes[p];
            var k = p;
            rows.Add(Row(probe.Unit == "%" ? $"{probe.Label}, 1%" : probe.Label, i =>
            {
                var w = weights[i][k];
                var flatBest = probes.Select((pr, j) => pr.Unit == "%" ? 0 : weights[i][j]).Max();
                var share = probe.Unit != "%" && flatBest > 0 ? $"  ({(w / flatBest).ToString("0.00", inv)})" : "";
                return w.ToString(Math.Abs(w) < 1 ? "0.000" : "0.00", inv) + share;
            }, $"Added {probe.Size.ToString("0", inv)}{probe.Unit} of it and simmed again; the gain divided by {probe.Size.ToString("0", inv)}. " +
               "In brackets: against the set's best stat a point (1.00)."));
        }
        return rows;
    }
}
